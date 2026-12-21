using System.Buffers.Binary;

namespace AstroneerTrainer.Engine;

/// <summary>
/// Safely invokes UE4 UFunctions (such as PlayController::SpawnActorAndAttemptPackage)
/// on Astroneer's real Game Thread via a non-destructive per-instance VMT shadow table
/// on PlayController::Tick (vtbl +0x468). Strictly for Single-Player / Local Host use.
/// </summary>
public sealed class GameThreadInvoker
{
    private const uint RemotePageSize = 0x4000;
    private const uint ShadowVtableSize = 0x2000;   // +0x0000 .. +0x1FFF (1024 slots)
    private const uint StubOffset = 0x2800;         // +0x2800 .. +0x28FF
    private const uint MailboxOffset = 0x2900;      // +0x2900 .. +0x29FF
    private const uint ParamsOffset = 0x2A00;       // +0x2A00 .. +0x2BFF

    // Verified UE 4.27 / Astroneer vtable offsets
    private const int ProcessEventVtblOffset = 0x220;   // UObject::ProcessEvent (index 68)
    private const int PlayControllerTickVtblOffset = 0x468; // APlayController::Tick(float) (index 141)

    // Verified CapsuleComponent ComponentToWorld FTransform offset
    private const ulong ComponentToWorldOffset = 0x1D0;

    private readonly ProcessMemory _mem;
    private readonly UE4Reflection _ue;

    private ulong _remotePage;
    private ulong _hookedController;
    private ulong _origVtable;
    private ulong _processEventAddr;
    private ulong _origTickAddr;
    private ulong _spawnUFunc;

    public GameThreadInvoker(ProcessMemory mem, UE4Reflection ue)
    {
        _mem = mem;
        _ue = ue;
    }

    public bool IsHookedFor(ulong controller)
        => _remotePage != 0 && _hookedController == controller && controller != 0;

    private bool EnsureHooked(ulong playController, out string error)
    {
        error = string.Empty;
        if (!ProcessMemory.IsValidPointer(playController))
        {
            error = "PlayController bulunamadı.";
            return false;
        }

        if (IsHookedFor(playController))
        {
            // Verify vtable pointer is still our shadow vtable
            ulong curVtbl = _mem.ReadUInt64(playController);
            if (curVtbl == _remotePage)
                return true;
            Unhook(writeBack: false);
        }
        else if (_remotePage != 0)
        {
            Unhook(writeBack: true);
        }

        _spawnUFunc = _ue.FindUFunction(playController, "SpawnActorAndAttemptPackage");
        if (!ProcessMemory.IsValidPointer(_spawnUFunc))
        {
            error = "SpawnActorAndAttemptPackage fonksiyonu bulunamadı.";
            return false;
        }

        ulong origVtbl = _mem.ReadUInt64(playController);
        if (!ProcessMemory.IsValidPointer(origVtbl))
        {
            error = "PlayController vtable okunamadı.";
            return false;
        }

        ulong peAddr = _mem.ReadUInt64(origVtbl + ProcessEventVtblOffset);
        ulong tickAddr = _mem.ReadUInt64(origVtbl + PlayControllerTickVtblOffset);
        ulong modEnd = _mem.ModuleBase + _mem.ModuleSize;

        if (peAddr < _mem.ModuleBase || peAddr >= modEnd ||
            tickAddr < _mem.ModuleBase || tickAddr >= modEnd)
        {
            error = "ProcessEvent veya PlayerTick adresi doğrulanamadı.";
            return false;
        }

        // Copy original vtable safely in 256-byte chunks
        byte[] vtblCopy = new byte[ShadowVtableSize];
        int copied = 0;
        for (uint off = 0; off < ShadowVtableSize; off += 0x100)
        {
            byte[]? chunk = _mem.ReadBytes(origVtbl + off, 0x100);
            if (chunk is null)
                break;
            Buffer.BlockCopy(chunk, 0, vtblCopy, (int)off, 0x100);
            copied = (int)(off + 0x100);
        }

        if (copied < 0x1680)
        {
            error = "Vtable kopyalanamadı.";
            return false;
        }

        ulong remote = _mem.AllocateMemory(RemotePageSize);
        if (!ProcessMemory.IsValidPointer(remote))
        {
            error = "Oyun belleğinde çalışma alanı ayrılamadı.";
            return false;
        }

        ulong stubAddr = remote + StubOffset;
        ulong mailboxAddr = remote + MailboxOffset;
        ulong paramsAddr = remote + ParamsOffset;

        // Patch ONLY PlayController::Tick slot in our shadow vtable
        BinaryPrimitives.WriteUInt64LittleEndian(vtblCopy.AsSpan(PlayControllerTickVtblOffset), stubAddr);

        // Initialize Mailbox:
        // +0x00 int State = 0
        // +0x08 ulong TargetObject = playController
        // +0x10 ulong UFunction = _spawnUFunc
        // +0x18 ulong ParamsPtr = paramsAddr
        // +0x20 ulong ProcessEvent = peAddr
        // +0x28 ulong OrigTick = tickAddr
        byte[] mailbox = new byte[0x30];
        BinaryPrimitives.WriteInt32LittleEndian(mailbox.AsSpan(0x00), 0);
        BinaryPrimitives.WriteUInt64LittleEndian(mailbox.AsSpan(0x08), playController);
        BinaryPrimitives.WriteUInt64LittleEndian(mailbox.AsSpan(0x10), _spawnUFunc);
        BinaryPrimitives.WriteUInt64LittleEndian(mailbox.AsSpan(0x18), paramsAddr);
        BinaryPrimitives.WriteUInt64LittleEndian(mailbox.AsSpan(0x20), peAddr);
        BinaryPrimitives.WriteUInt64LittleEndian(mailbox.AsSpan(0x28), tickAddr);

        byte[] stub = BuildGameThreadDispatcherStub(mailboxAddr);

        if (!_mem.WriteBytes(remote, vtblCopy) ||
            !_mem.WriteBytes(stubAddr, stub) ||
            !_mem.WriteBytes(mailboxAddr, mailbox))
        {
            _mem.FreeMemory(remote);
            error = "Dispatcher belleğe yazılamadı.";
            return false;
        }

        // Atomically swap instance vtable pointer (8-byte aligned write)
        if (!_mem.WriteUInt64(playController, remote))
        {
            _mem.FreeMemory(remote);
            error = "PlayController vtable güncellenemedi.";
            return false;
        }

        _remotePage = remote;
        _hookedController = playController;
        _origVtable = origVtbl;
        _processEventAddr = peAddr;
        _origTickAddr = tickAddr;
        return true;
    }

    public bool SpawnItem(
        ulong playController,
        ulong pawn,
        ulong pickupClass,
        ulong itemTypeClass,
        bool packaged,
        int count,
        out string message)
    {
        message = string.Empty;
        if (!ProcessMemory.IsValidPointer(pickupClass))
        {
            message = "Öğe sınıfı bulunamadı.";
            return false;
        }

        if (!EnsureHooked(playController, out string hookErr))
        {
            message = hookErr;
            return false;
        }

        ReadPlayerBasis(pawn, out var rot, out var pos, out var fwd, out var right, out var up);

        int spawned = 0;
        count = Math.Clamp(count, 1, 10);

        for (int i = 0; i < count; i++)
        {
            float fwdDist = 145f + (i / 3) * 65f;
            float sideDist = count == 1 ? 0f : ((i % 3) - 1) * 58f;
            float upDist = 90f;

            float sx = pos.x + fwd.x * fwdDist + right.x * sideDist + up.x * upDist;
            float sy = pos.y + fwd.y * fwdDist + right.y * sideDist + up.y * upDist;
            float sz = pos.z + fwd.z * fwdDist + right.z * sideDist + up.z * upDist;

            // Build SpawnActorAndAttemptPackage params struct (0x58 bytes):
            // +0x00 ObjClass (8B)
            // +0x10 SpawnTransform (48B: Quat[16], Trans[16], Scale[16])
            // +0x40 ItemType (8B)
            // +0x48 CreativeMode (1B) -> auto-packages large tier items when true
            // +0x49 autoGrab (1B)
            // +0x50 ReturnValue (8B)
            byte[] pbuf = new byte[0x58];
            BinaryPrimitives.WriteUInt64LittleEndian(pbuf.AsSpan(0x00), pickupClass);

            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x10), rot.x);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x14), rot.y);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x18), rot.z);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x1C), rot.w);

            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x20), sx);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x24), sy);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x28), sz);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x2C), 0f);

            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x30), 1f);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x34), 1f);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x38), 1f);
            BinaryPrimitives.WriteSingleLittleEndian(pbuf.AsSpan(0x3C), 0f);

            BinaryPrimitives.WriteUInt64LittleEndian(pbuf.AsSpan(0x40), itemTypeClass);
            pbuf[0x48] = packaged ? (byte)1 : (byte)0;
            pbuf[0x49] = 0; // autoGrab = false

            ulong paramsAddr = _remotePage + ParamsOffset;
            ulong mailboxAddr = _remotePage + MailboxOffset;

            if (!_mem.WriteBytes(paramsAddr, pbuf))
            {
                message = "Spawn parametreleri yazılamadı.";
                return false;
            }

            // Ensure target & function pointers are current, then signal State = 1 (Pending)
            _mem.WriteUInt64(mailboxAddr + 0x08, playController);
            _mem.WriteUInt64(mailboxAddr + 0x10, _spawnUFunc);
            _mem.WriteUInt64(mailboxAddr + 0x18, paramsAddr);
            _mem.WriteUInt64(mailboxAddr + 0x20, _processEventAddr);
            _mem.WriteUInt64(mailboxAddr + 0x28, _origTickAddr);
            _mem.WriteInt32(mailboxAddr + 0x00, 1);

            // Wait up to 800ms for Game Thread to execute ProcessEvent (typically 1 frame = ~16ms)
            bool done = false;
            for (int wait = 0; wait < 80; wait++)
            {
                Thread.Sleep(10);
                int st = _mem.ReadInt32(mailboxAddr + 0x00);
                if (st == 3)
                {
                    done = true;
                    break;
                }
            }

            _mem.WriteInt32(mailboxAddr + 0x00, 0);

            if (!done)
            {
                message = "Oyun duraklatılmış olabilir (Game Thread yanıt vermedi).";
                return spawned > 0;
            }

            spawned++;
        }

        message = spawned == 1 ? "Önünüzde oluşturuldu!" : $"{spawned} adet önünüzde oluşturuldu!";
        return true;
    }

    private void ReadPlayerBasis(
        ulong pawn,
        out (float x, float y, float z, float w) rot,
        out (float x, float y, float z) pos,
        out (float x, float y, float z) fwd,
        out (float x, float y, float z) right,
        out (float x, float y, float z) up)
    {
        rot = (0f, 0f, 0f, 1f);
        pos = (0f, 0f, 0f);
        fwd = (1f, 0f, 0f);
        right = (0f, 1f, 0f);
        up = (0f, 0f, 1f);

        ulong root = _ue.ReadObjectProperty(pawn, "RootComponent");
        if (!ProcessMemory.IsValidPointer(root))
            return;

        // Try reading ComponentToWorld FTransform at RootComponent + 0x1D0
        byte[]? ctw = _mem.ReadBytes(root + ComponentToWorldOffset, 48);
        if (ctw is not null)
        {
            float qx = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x00));
            float qy = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x04));
            float qz = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x08));
            float qw = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x0C));
            float px = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x10));
            float py = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x14));
            float pz = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x18));
            float sx = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x20));
            float sy = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x24));
            float sz = BinaryPrimitives.ReadSingleLittleEndian(ctw.AsSpan(0x28));

            float qLenSq = qx * qx + qy * qy + qz * qz + qw * qw;
            if (Math.Abs(sx - 1f) < 0.1f && Math.Abs(sy - 1f) < 0.1f && Math.Abs(sz - 1f) < 0.1f &&
                qLenSq > 0.8f && qLenSq < 1.2f)
            {
                rot = (qx, qy, qz, qw);
                pos = (px, py, pz);

                // Quaternion rotation matrix columns = local Forward (+X), Right (+Y), Up (+Z)
                fwd = (
                    1f - 2f * (qy * qy + qz * qz),
                    2f * (qx * qy + qw * qz),
                    2f * (qx * qz - qw * qy));
                right = (
                    2f * (qx * qy - qw * qz),
                    1f - 2f * (qx * qx + qz * qz),
                    2f * (qy * qz + qw * qx));
                up = (
                    2f * (qx * qz + qw * qy),
                    2f * (qy * qz - qw * qx),
                    1f - 2f * (qx * qx + qy * qy));
                return;
            }
        }

        // Fallback: dynamic RelativeLocation property
        if (_ue.TryGetProperty(root, "RelativeLocation", out var locProp))
        {
            byte[]? lb = _mem.ReadBytes(root + (ulong)locProp.Offset, 12);
            if (lb is not null)
            {
                pos = (
                    BinaryPrimitives.ReadSingleLittleEndian(lb.AsSpan(0)),
                    BinaryPrimitives.ReadSingleLittleEndian(lb.AsSpan(4)),
                    BinaryPrimitives.ReadSingleLittleEndian(lb.AsSpan(8)));
            }
        }
    }

    /// <summary>
    /// 75-byte Capstone-verified x64 Game-Thread dispatcher stub.
    /// Runs on PlayController::Tick(rcx=this, xmm1=DeltaSeconds), checks Mailbox.State == 1,
    /// invokes UObject::ProcessEvent with 16-byte stack alignment, and tail-jumps to OrigTick.
    /// </summary>
    private static byte[] BuildGameThreadDispatcherStub(ulong mailboxAddr)
    {
        var stub = new byte[75];
        int o = 0;

        // 0x00: mov rax, imm64(mailboxAddr)
        stub[o++] = 0x48; stub[o++] = 0xB8;
        BinaryPrimitives.WriteUInt64LittleEndian(stub.AsSpan(o), mailboxAddr); o += 8;

        // 0x0A: cmp dword ptr [rax], 1
        stub[o++] = 0x83; stub[o++] = 0x38; stub[o++] = 0x01;

        // 0x0D: jne +0x39 (-> 0x48)
        stub[o++] = 0x75; stub[o++] = 0x39;

        // 0x0F: push rcx; push rbx; sub rsp, 0x38; mov rbx, rax
        stub[o++] = 0x51;
        stub[o++] = 0x53;
        stub[o++] = 0x48; stub[o++] = 0x83; stub[o++] = 0xEC; stub[o++] = 0x38;
        stub[o++] = 0x48; stub[o++] = 0x89; stub[o++] = 0xC3;

        // 0x18: movss dword ptr [rsp + 0x20], xmm1
        stub[o++] = 0xF3; stub[o++] = 0x0F; stub[o++] = 0x11; stub[o++] = 0x4C; stub[o++] = 0x24; stub[o++] = 0x20;

        // 0x1E: mov dword ptr [rbx], 2 (Executing)
        stub[o++] = 0xC7; stub[o++] = 0x03; stub[o++] = 0x02; stub[o++] = 0x00; stub[o++] = 0x00; stub[o++] = 0x00;

        // 0x24: mov rcx, [rbx+0x08]; mov rdx, [rbx+0x10]; mov r8, [rbx+0x18]
        stub[o++] = 0x48; stub[o++] = 0x8B; stub[o++] = 0x4B; stub[o++] = 0x08;
        stub[o++] = 0x48; stub[o++] = 0x8B; stub[o++] = 0x53; stub[o++] = 0x10;
        stub[o++] = 0x4C; stub[o++] = 0x8B; stub[o++] = 0x43; stub[o++] = 0x18;

        // 0x30: call qword ptr [rbx + 0x20] (ProcessEvent)
        stub[o++] = 0xFF; stub[o++] = 0x53; stub[o++] = 0x20;

        // 0x33: mov dword ptr [rbx], 3 (Done)
        stub[o++] = 0xC7; stub[o++] = 0x03; stub[o++] = 0x03; stub[o++] = 0x00; stub[o++] = 0x00; stub[o++] = 0x00;

        // 0x39: movss xmm1, dword ptr [rsp + 0x20]
        stub[o++] = 0xF3; stub[o++] = 0x0F; stub[o++] = 0x10; stub[o++] = 0x4C; stub[o++] = 0x24; stub[o++] = 0x20;

        // 0x3F: mov rax, rbx; add rsp, 0x38; pop rbx; pop rcx
        stub[o++] = 0x48; stub[o++] = 0x89; stub[o++] = 0xD8;
        stub[o++] = 0x48; stub[o++] = 0x83; stub[o++] = 0xC4; stub[o++] = 0x38;
        stub[o++] = 0x5B;
        stub[o++] = 0x59;

        // 0x48: jmp qword ptr [rax + 0x28] (OrigTick)
        stub[o++] = 0xFF; stub[o++] = 0x60; stub[o++] = 0x28;

        return stub;
    }

    public void Unhook(bool writeBack = true)
    {
        if (_remotePage == 0)
            return;

        if (writeBack && _mem.IsAttached && ProcessMemory.IsValidPointer(_hookedController) && ProcessMemory.IsValidPointer(_origVtable))
        {
            ulong curVtbl = _mem.ReadUInt64(_hookedController);
            if (curVtbl == _remotePage)
            {
                _mem.WriteUInt64(_hookedController, _origVtable);
                Thread.Sleep(60); // Allow any in-flight Game Thread tick frame to exit stub
            }
        }

        if (_mem.IsAttached)
            _mem.FreeMemory(_remotePage);

        _remotePage = 0;
        _hookedController = 0;
        _origVtable = 0;
        _processEventAddr = 0;
        _origTickAddr = 0;
    }
}
