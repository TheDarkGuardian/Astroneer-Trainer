using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace AstroneerTrainer.Engine;

public sealed class ProcessMemory : IDisposable
{
    private IntPtr _handle;
    private readonly byte[] _smallBuf = new byte[8];

    public uint ProcessId { get; private set; }
    public ulong ModuleBase { get; private set; }
    public uint ModuleSize { get; private set; }
    public string ModulePath { get; private set; } = string.Empty;
    public bool IsAttached => _handle != IntPtr.Zero && IsProcessAlive();

    public static bool TryFindProcess(string exeName, out uint pid)
    {
        pid = 0;
        IntPtr snap = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1))
            return false;

        try
        {
            var entry = new NativeMethods.PROCESSENTRY32W
            {
                dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>()
            };

            if (NativeMethods.Process32FirstW(snap, ref entry))
            {
                do
                {
                    if (string.Equals(entry.szExeFile, exeName, StringComparison.OrdinalIgnoreCase))
                    {
                        pid = entry.th32ProcessID;
                        return true;
                    }
                }
                while (NativeMethods.Process32NextW(snap, ref entry));
            }
        }
        finally
        {
            NativeMethods.CloseHandle(snap);
        }

        return false;
    }

    public bool Attach(string exeName, out string error)
    {
        Detach();
        error = string.Empty;

        if (!TryFindProcess(exeName, out uint pid))
        {
            error = "Oyun işlemi bulunamadı.";
            return false;
        }

        IntPtr h = NativeMethods.OpenProcess(NativeMethods.PROCESS_TRAINER_ACCESS, false, pid);
        if (h == IntPtr.Zero)
        {
            int err = Marshal.GetLastWin32Error();
            error = err == 5
                ? "Erişim reddedildi (Yönetici olarak çalıştırmayı deneyin)."
                : $"İşlem açılamadı (Hata kodu: {err}).";
            return false;
        }

        if (!TryGetMainModule(pid, exeName, out ulong baseAddr, out uint modSize, out string modPath))
        {
            NativeMethods.CloseHandle(h);
            error = "Ana oyun modülü okunamadı.";
            return false;
        }

        _handle = h;
        ProcessId = pid;
        ModuleBase = baseAddr;
        ModuleSize = modSize;
        ModulePath = modPath;
        return true;
    }

    public void Detach()
    {
        if (_handle != IntPtr.Zero)
        {
            NativeMethods.CloseHandle(_handle);
            _handle = IntPtr.Zero;
        }
        ProcessId = 0;
        ModuleBase = 0;
        ModuleSize = 0;
        ModulePath = string.Empty;
    }

    public bool IsProcessAlive()
    {
        if (_handle == IntPtr.Zero)
            return false;
        return NativeMethods.GetExitCodeProcess(_handle, out uint code) && code == 259; // STILL_ACTIVE
    }

    private static bool TryGetMainModule(uint pid, string moduleName, out ulong baseAddr, out uint modSize, out string path)
    {
        baseAddr = 0;
        modSize = 0;
        path = string.Empty;

        IntPtr snap = NativeMethods.CreateToolhelp32Snapshot(
            NativeMethods.TH32CS_SNAPMODULE | NativeMethods.TH32CS_SNAPMODULE32, pid);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1))
            return false;

        try
        {
            var entry = new NativeMethods.MODULEENTRY32W
            {
                dwSize = (uint)Marshal.SizeOf<NativeMethods.MODULEENTRY32W>()
            };

            if (NativeMethods.Module32FirstW(snap, ref entry))
            {
                do
                {
                    if (string.Equals(entry.szModule, moduleName, StringComparison.OrdinalIgnoreCase))
                    {
                        baseAddr = unchecked((ulong)entry.modBaseAddr.ToInt64());
                        modSize = entry.modBaseSize;
                        path = entry.szExePath ?? string.Empty;
                        return true;
                    }
                }
                while (NativeMethods.Module32NextW(snap, ref entry));
            }
        }
        finally
        {
            NativeMethods.CloseHandle(snap);
        }

        return false;
    }

    public static bool IsValidPointer(ulong addr) => addr >= 0x10000 && addr <= 0x7FFFFFFFFFFF;

    public bool ReadBytes(ulong address, byte[] buffer, int length)
    {
        if (_handle == IntPtr.Zero || !IsValidPointer(address) || length <= 0)
            return false;

        return NativeMethods.ReadProcessMemory(
            _handle,
            new UIntPtr(address),
            buffer,
            new UIntPtr((uint)length),
            out UIntPtr read) && read.ToUInt64() == (ulong)length;
    }

    public byte[]? ReadBytes(ulong address, int length)
    {
        if (_handle == IntPtr.Zero || !IsValidPointer(address) || length <= 0)
            return null;

        byte[] buf = new byte[length];
        return ReadBytes(address, buf, length) ? buf : null;
    }

    public bool WriteBytes(ulong address, byte[] data)
    {
        if (_handle == IntPtr.Zero || !IsValidPointer(address) || data.Length == 0)
            return false;

        return NativeMethods.WriteProcessMemory(
            _handle,
            new UIntPtr(address),
            data,
            new UIntPtr((uint)data.Length),
            out UIntPtr written) && written.ToUInt64() == (ulong)data.Length;
    }

    public bool WriteProtectedBytes(ulong address, byte[] data)
    {
        if (_handle == IntPtr.Zero || !IsValidPointer(address) || data.Length == 0)
            return false;

        if (!NativeMethods.VirtualProtectEx(
                _handle,
                new UIntPtr(address),
                new UIntPtr((uint)data.Length),
                NativeMethods.PAGE_EXECUTE_READWRITE,
                out uint oldProtect))
        {
            return false;
        }

        try
        {
            return WriteBytes(address, data);
        }
        finally
        {
            NativeMethods.VirtualProtectEx(
                _handle,
                new UIntPtr(address),
                new UIntPtr((uint)data.Length),
                oldProtect,
                out _);
        }
    }

    public ulong ReadUInt64(ulong address)
    {
        return ReadBytes(address, _smallBuf, 8)
            ? BinaryPrimitives.ReadUInt64LittleEndian(_smallBuf)
            : 0;
    }

    public uint ReadUInt32(ulong address)
    {
        return ReadBytes(address, _smallBuf, 4)
            ? BinaryPrimitives.ReadUInt32LittleEndian(_smallBuf)
            : 0;
    }

    public int ReadInt32(ulong address)
    {
        return ReadBytes(address, _smallBuf, 4)
            ? BinaryPrimitives.ReadInt32LittleEndian(_smallBuf)
            : 0;
    }

    public ushort ReadUInt16(ulong address)
    {
        return ReadBytes(address, _smallBuf, 2)
            ? BinaryPrimitives.ReadUInt16LittleEndian(_smallBuf)
            : (ushort)0;
    }

    public byte ReadByte(ulong address)
    {
        return ReadBytes(address, _smallBuf, 1) ? _smallBuf[0] : (byte)0;
    }

    public float ReadFloat(ulong address)
    {
        return ReadBytes(address, _smallBuf, 4)
            ? BinaryPrimitives.ReadSingleLittleEndian(_smallBuf)
            : 0f;
    }

    public bool WriteByte(ulong address, byte value)
    {
        _smallBuf[0] = value;
        return NativeMethods.WriteProcessMemory(
            _handle, new UIntPtr(address), _smallBuf, new UIntPtr(1), out _);
    }

    public bool WriteInt32(ulong address, int value)
    {
        byte[] buf = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(buf, value);
        return WriteBytes(address, buf);
    }

    public bool WriteUInt64(ulong address, ulong value)
    {
        byte[] buf = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(buf, value);
        return WriteBytes(address, buf);
    }

    public ulong AllocateMemory(uint size)
    {
        if (_handle == IntPtr.Zero || size == 0)
            return 0;

        UIntPtr ptr = NativeMethods.VirtualAllocEx(
            _handle,
            UIntPtr.Zero,
            new UIntPtr(size),
            NativeMethods.MEM_COMMIT | NativeMethods.MEM_RESERVE,
            NativeMethods.PAGE_EXECUTE_READWRITE);
        return ptr.ToUInt64();
    }

    public bool FreeMemory(ulong address)
    {
        if (_handle == IntPtr.Zero || !IsValidPointer(address))
            return false;

        return NativeMethods.VirtualFreeEx(
            _handle,
            new UIntPtr(address),
            UIntPtr.Zero,
            NativeMethods.MEM_RELEASE);
    }

    public bool WriteFloat(ulong address, float value)
    {
        byte[] buf = new byte[4];
        BinaryPrimitives.WriteSingleLittleEndian(buf, value);
        return WriteBytes(address, buf);
    }

    public bool ReadBoolBit(ulong address, byte mask)
    {
        return (ReadByte(address) & mask) != 0;
    }

    public bool WriteBoolBit(ulong address, byte mask, bool value)
    {
        byte cur = ReadByte(address);
        byte next = value ? (byte)(cur | mask) : (byte)(cur & ~mask);
        if (next == cur)
            return true;
        return WriteByte(address, next);
    }

    /// <summary>
    /// Reads the .text section bounds from the remote PE header for fast AOB scanning.
    /// </summary>
    public (ulong startAddr, uint size) GetTextSectionRange()
    {
        byte[]? header = ReadBytes(ModuleBase, 0x1000);
        if (header is null || header[0] != (byte)'M' || header[1] != (byte)'Z')
            return (ModuleBase, Math.Min(ModuleSize, 0x5000000u));

        int eLfanew = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(0x3C));
        if (eLfanew <= 0 || eLfanew + 0x100 > header.Length)
            return (ModuleBase, Math.Min(ModuleSize, 0x5000000u));

        ushort numSections = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(eLfanew + 6));
        ushort optSize = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(eLfanew + 20));
        int secOff = eLfanew + 24 + optSize;

        for (int i = 0; i < numSections && secOff + (i + 1) * 40 <= header.Length; i++)
        {
            int o = secOff + i * 40;
            if (header[o] == '.' && header[o + 1] == 't' && header[o + 2] == 'e' && header[o + 3] == 'x' && header[o + 4] == 't')
            {
                uint vSize = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(o + 8));
                uint vAddr = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(o + 12));
                return (ModuleBase + vAddr, vSize);
            }
        }

        return (ModuleBase, Math.Min(ModuleSize, 0x5000000u));
    }

    /// <summary>
    /// Fast chunked AOB pattern scanner over a pre-read buffer. Pattern format: "48 8B 1D ?? ?? ?? ?? 48 85 DB".
    /// </summary>
    public static int FindPatternInBuffer(byte[] buffer, string pattern)
    {
        string[] parts = pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        byte[] pat = new byte[parts.Length];
        bool[] mask = new bool[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == "?" || parts[i] == "??")
            {
                mask[i] = false;
            }
            else
            {
                pat[i] = Convert.ToByte(parts[i], 16);
                mask[i] = true;
            }
        }

        if (pat.Length == 0 || buffer.Length < pat.Length)
            return -1;

        byte first = pat[0];
        bool firstCheck = mask[0];
        int limit = buffer.Length - pat.Length;

        for (int i = 0; i <= limit; i++)
        {
            if (firstCheck && buffer[i] != first)
                continue;

            bool matched = true;
            for (int j = 1; j < pat.Length; j++)
            {
                if (mask[j] && buffer[i + j] != pat[j])
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
                return i;
        }

        return -1;
    }

    public ulong ResolveRipRelative(byte[] textBuffer, ulong textBaseAddr, int matchIndex, int ripOffset, int instrLength)
    {
        int rel = BinaryPrimitives.ReadInt32LittleEndian(textBuffer.AsSpan(matchIndex + ripOffset));
        ulong instrAddr = textBaseAddr + (ulong)matchIndex;
        return unchecked((ulong)((long)instrAddr + instrLength + rel));
    }

    public void Dispose()
    {
        Detach();
    }
}
