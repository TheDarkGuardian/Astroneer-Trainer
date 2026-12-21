using System.Buffers.Binary;
using System.Text;

namespace AstroneerTrainer.Engine;

public readonly record struct UEPropertyInfo(
    string Name,
    string TypeName,
    string OwnerClass,
    int Offset,
    byte BoolByteOffset,
    byte BoolByteMask,
    ulong StructPtr = 0);

public sealed class UE4Reflection
{
    private readonly ProcessMemory _mem;

    // Known verified RVAs for Astroneer 1.47.12.0 Steam Shipping (used only as fallback if AOB fails)
    private const ulong FallbackGNamesRva = 0x0660E1C0;
    private const ulong FallbackGWorldRva = 0x06791A18;
    private const ulong FallbackGObjectsRva = 0x0664A9F0;
    private const ulong FallbackIsFuelFreeCreativeRva = 0x0193E700;

    // Standard UE 4.25-4.27 struct offsets (verified live on Astro-Win64-Shipping.exe)
    private const int UObjectClassOffset = 0x10;
    private const int UObjectNameOffset = 0x18;
    private const int UObjectOuterOffset = 0x20;
    private const int UStructSuperOffset = 0x40;
    private const int UStructChildrenOffset = 0x48;
    private const int UStructChildPropertiesOffset = 0x50;
    private const int UFieldNextOffset = 0x28;
    private const int UClassDefaultObjectOffset = 0x118;
    private const int FFieldClassOffset = 0x08;
    private const int FFieldNextOffset = 0x20;
    private const int FFieldNameOffset = 0x28;
    private const int FPropertyOffsetInternal = 0x4C;
    private const int FStructPropertyStructOffset = 0x78;
    private const int FBoolByteOffset = 0x79;
    private const int FBoolByteMask = 0x7A;
    private const int FUObjectItemSize = 24;
    private const int ElementsPerChunk = 65536;

    public ulong GNamesAddr { get; private set; }
    public ulong GWorldPtrAddr { get; private set; }
    public ulong GObjectsAddr { get; private set; }
    public ulong IsFuelFreeCreativeAddr { get; private set; }
    public bool IsInitialized { get; private set; }
    public string ResolveMethod { get; private set; } = string.Empty;

    private readonly Dictionary<uint, string> _nameCache = new(4096);
    private readonly Dictionary<ulong, Dictionary<string, UEPropertyInfo>> _classPropCache = new(256);
    private readonly Dictionary<ulong, string> _classNameCache = new(256);
    private readonly Dictionary<string, ulong> _knownClassPtrs = new(StringComparer.Ordinal);

    public UE4Reflection(ProcessMemory mem)
    {
        _mem = mem;
    }

    public void ClearCaches()
    {
        _nameCache.Clear();
        _classPropCache.Clear();
        _classNameCache.Clear();
        _knownClassPtrs.Clear();
    }

    public bool Initialize(out string error)
    {
        ClearCaches();
        IsInitialized = false;
        error = string.Empty;

        var (textStart, textSize) = _mem.GetTextSectionRange();
        byte[]? textBuf = _mem.ReadBytes(textStart, (int)Math.Min(textSize, 0x5500000u));

        int aobHits = 0;

        // 1. Resolve GNames (FNamePool)
        GNamesAddr = 0;
        if (textBuf is not null)
        {
            int idx = ProcessMemory.FindPatternInBuffer(textBuf, "74 09 48 8D 15 ?? ?? ?? ?? EB 16");
            if (idx >= 0)
            {
                GNamesAddr = _mem.ResolveRipRelative(textBuf, textStart, idx, 5, 9);
                aobHits++;
            }
            else
            {
                idx = ProcessMemory.FindPatternInBuffer(textBuf, "48 8D 05 ?? ?? ?? ?? EB 13");
                if (idx >= 0)
                {
                    GNamesAddr = _mem.ResolveRipRelative(textBuf, textStart, idx, 3, 7);
                    aobHits++;
                }
            }
        }
        if (GNamesAddr == 0 || !ValidateGNames(GNamesAddr))
        {
            ulong fb = _mem.ModuleBase + FallbackGNamesRva;
            if (ValidateGNames(fb))
                GNamesAddr = fb;
            else
            {
                error = "UE4 FNamePool (GNames) imzası doğrulanamadı.";
                return false;
            }
        }

        // 2. Resolve GWorld (UWorld**)
        GWorldPtrAddr = 0;
        if (textBuf is not null)
        {
            int idx = ProcessMemory.FindPatternInBuffer(textBuf, "48 8B 1D ?? ?? ?? ?? 48 85 DB 74 ?? 41 B0 01");
            if (idx >= 0)
            {
                GWorldPtrAddr = _mem.ResolveRipRelative(textBuf, textStart, idx, 3, 7);
                aobHits++;
            }
        }
        if (GWorldPtrAddr == 0 || !ValidateGWorld(GWorldPtrAddr))
        {
            ulong fb = _mem.ModuleBase + FallbackGWorldRva;
            if (ValidateGWorld(fb))
                GWorldPtrAddr = fb;
            else
            {
                error = "UE4 GWorld imzası doğrulanamadı.";
                return false;
            }
        }

        // 3. Resolve GObjects (FUObjectArray.ObjObjects.Objects)
        GObjectsAddr = 0;
        if (textBuf is not null)
        {
            int idx = ProcessMemory.FindPatternInBuffer(textBuf, "48 8B 05 ?? ?? ?? ?? 48 8B 0C C8 48 8D 04 D1");
            if (idx >= 0)
            {
                GObjectsAddr = _mem.ResolveRipRelative(textBuf, textStart, idx, 3, 7);
                aobHits++;
            }
        }
        if (GObjectsAddr == 0 || !ValidateGObjects(GObjectsAddr))
        {
            ulong fb = _mem.ModuleBase + FallbackGObjectsRva;
            if (ValidateGObjects(fb))
                GObjectsAddr = fb;
            else
            {
                error = "UE4 GObjects imzası doğrulanamadı.";
                return false;
            }
        }

        // 4. Resolve AstroGameState::IsFuelFreeCreative (unique 24-byte pattern)
        IsFuelFreeCreativeAddr = 0;
        if (textBuf is not null)
        {
            int idx = ProcessMemory.FindPatternInBuffer(
                textBuf,
                "F6 81 C2 08 00 00 02 74 0C F6 81 C1 08 00 00 40 74 03 B0 01 C3 32 C0 C3");
            if (idx >= 0)
                IsFuelFreeCreativeAddr = textStart + (ulong)idx;
        }
        if (IsFuelFreeCreativeAddr == 0)
        {
            ulong fb = _mem.ModuleBase + FallbackIsFuelFreeCreativeRva;
            byte[]? probe = _mem.ReadBytes(fb, 4);
            if (probe is not null &&
                ((probe[0] == 0xF6 && probe[1] == 0x81) || (probe[0] == 0xB0 && probe[1] == 0x01 && probe[2] == 0xC3)))
            {
                IsFuelFreeCreativeAddr = fb;
            }
        }

        ResolveMethod = aobHits == 3 ? "AOB Otomatik" : $"Hibrit ({aobHits}/3 AOB)";
        IsInitialized = true;
        return true;
    }

    private bool ValidateGNames(ulong candidate)
    {
        if (!ProcessMemory.IsValidPointer(candidate))
            return false;

        ulong saved = GNamesAddr;
        GNamesAddr = candidate;
        _nameCache.Clear();
        string zero = GetFName(0);
        GNamesAddr = saved;
        return zero == "None";
    }

    private bool ValidateGWorld(ulong candidate)
    {
        if (!ProcessMemory.IsValidPointer(candidate))
            return false;

        ulong world = _mem.ReadUInt64(candidate);
        if (world == 0)
            return true; // Game might be on a loading transition screen
        if (!ProcessMemory.IsValidPointer(world))
            return false;

        return GetObjectClassName(world) == "World";
    }

    private bool ValidateGObjects(ulong candidate)
    {
        if (!ProcessMemory.IsValidPointer(candidate))
            return false;

        ulong chunks = _mem.ReadUInt64(candidate);
        int num = _mem.ReadInt32(candidate + 0x14);
        return ProcessMemory.IsValidPointer(chunks) && num > 1000 && num < 5_000_000;
    }

    public string GetFName(uint comparisonIndex)
    {
        if (_nameCache.TryGetValue(comparisonIndex, out string? cached))
            return cached;

        uint chunkIdx = comparisonIndex >> 16;
        uint offset = (comparisonIndex & 0xFFFF) * 2;
        ulong chunkPtr = _mem.ReadUInt64(GNamesAddr + 0x10 + (ulong)chunkIdx * 8);
        if (!ProcessMemory.IsValidPointer(chunkPtr))
            return string.Empty;

        ushort header = _mem.ReadUInt16(chunkPtr + offset);
        bool isWide = (header & 1) != 0;
        int len = header >> 6;
        if (len <= 0 || len > 512)
            return string.Empty;

        int byteLen = isWide ? len * 2 : len;
        byte[]? raw = _mem.ReadBytes(chunkPtr + offset + 2, byteLen);
        if (raw is null)
            return string.Empty;

        string result = isWide
            ? Encoding.Unicode.GetString(raw)
            : Encoding.ASCII.GetString(raw);

        _nameCache[comparisonIndex] = result;
        return result;
    }

    public ulong GetObjectClass(ulong obj)
        => ProcessMemory.IsValidPointer(obj) ? _mem.ReadUInt64(obj + UObjectClassOffset) : 0;

    public ulong GetObjectOuter(ulong obj)
        => ProcessMemory.IsValidPointer(obj) ? _mem.ReadUInt64(obj + UObjectOuterOffset) : 0;

    public string GetObjectName(ulong obj)
    {
        if (!ProcessMemory.IsValidPointer(obj))
            return string.Empty;

        uint idx = _mem.ReadUInt32(obj + UObjectNameOffset);
        uint num = _mem.ReadUInt32(obj + UObjectNameOffset + 4);
        string baseName = GetFName(idx);
        return num > 0 ? $"{baseName}_{num - 1}" : baseName;
    }

    public string GetObjectBaseName(ulong obj)
    {
        if (!ProcessMemory.IsValidPointer(obj))
            return string.Empty;
        return GetFName(_mem.ReadUInt32(obj + UObjectNameOffset));
    }

    public string GetObjectClassName(ulong obj)
    {
        ulong cls = GetObjectClass(obj);
        if (!ProcessMemory.IsValidPointer(cls))
            return string.Empty;

        if (_classNameCache.TryGetValue(cls, out string? name))
            return name;

        name = GetObjectBaseName(cls);
        if (!string.IsNullOrEmpty(name))
            _classNameCache[cls] = name;
        return name;
    }

    public bool IsA(ulong obj, ulong targetClassPtr)
    {
        if (!ProcessMemory.IsValidPointer(obj) || !ProcessMemory.IsValidPointer(targetClassPtr))
            return false;

        ulong cls = GetObjectClass(obj);
        int guard = 0;
        while (ProcessMemory.IsValidPointer(cls) && guard++ < 32)
        {
            if (cls == targetClassPtr)
                return true;
            cls = _mem.ReadUInt64(cls + UStructSuperOffset);
        }
        return false;
    }

    public Dictionary<string, UEPropertyInfo> GetClassProperties(ulong uclass)
    {
        if (_classPropCache.TryGetValue(uclass, out var cached))
            return cached;

        var props = new Dictionary<string, UEPropertyInfo>(StringComparer.Ordinal);
        ulong cls = uclass;
        int classGuard = 0;

        while (ProcessMemory.IsValidPointer(cls) && classGuard++ < 32)
        {
            string ownerName = GetObjectBaseName(cls);
            ulong field = _mem.ReadUInt64(cls + UStructChildPropertiesOffset);
            int fieldGuard = 0;

            while (ProcessMemory.IsValidPointer(field) && fieldGuard++ < 2048)
            {
                string propName = GetFName(_mem.ReadUInt32(field + FFieldNameOffset));
                if (!string.IsNullOrEmpty(propName) && !props.ContainsKey(propName))
                {
                    ulong ffieldCls = _mem.ReadUInt64(field + FFieldClassOffset);
                    string typeName = ProcessMemory.IsValidPointer(ffieldCls)
                        ? GetFName(_mem.ReadUInt32(ffieldCls))
                        : string.Empty;

                    int offset = _mem.ReadInt32(field + FPropertyOffsetInternal);
                    byte bOff = 0;
                    byte bMask = 1;
                    ulong structPtr = 0;
                    if (typeName == "BoolProperty")
                    {
                        bOff = _mem.ReadByte(field + FBoolByteOffset);
                        bMask = _mem.ReadByte(field + FBoolByteMask);
                    }
                    else if (typeName == "StructProperty")
                    {
                        structPtr = _mem.ReadUInt64(field + FStructPropertyStructOffset);
                    }

                    props[propName] = new UEPropertyInfo(propName, typeName, ownerName, offset, bOff, bMask, structPtr);
                }

                field = _mem.ReadUInt64(field + FFieldNextOffset);
            }

            cls = _mem.ReadUInt64(cls + UStructSuperOffset);
        }

        _classPropCache[uclass] = props;
        return props;
    }

    public bool TryGetProperty(ulong obj, string propName, out UEPropertyInfo info)
    {
        info = default;
        ulong cls = GetObjectClass(obj);
        if (!ProcessMemory.IsValidPointer(cls))
            return false;

        var props = GetClassProperties(cls);
        return props.TryGetValue(propName, out info);
    }

    public bool TryGetStructFieldOffset(ulong obj, string structPropName, string fieldName, out int totalOffset)
    {
        totalOffset = 0;
        if (!TryGetProperty(obj, structPropName, out var structProp) || !ProcessMemory.IsValidPointer(structProp.StructPtr))
            return false;

        var fields = GetClassProperties(structProp.StructPtr);
        if (!fields.TryGetValue(fieldName, out var fieldProp))
            return false;

        totalOffset = structProp.Offset + fieldProp.Offset;
        return true;
    }

    public ulong ReadObjectProperty(ulong obj, string propName)
    {
        return TryGetProperty(obj, propName, out var prop)
            ? _mem.ReadUInt64(obj + (ulong)prop.Offset)
            : 0;
    }

    public (ulong dataPtr, int count) ReadTArrayProperty(ulong obj, string propName)
    {
        if (!TryGetProperty(obj, propName, out var prop))
            return (0, 0);
        ulong addr = obj + (ulong)prop.Offset;
        return (_mem.ReadUInt64(addr), _mem.ReadInt32(addr + 8));
    }

    public float ReadFloatProperty(ulong obj, string propName, float fallback = 0f)
    {
        return TryGetProperty(obj, propName, out var prop)
            ? _mem.ReadFloat(obj + (ulong)prop.Offset)
            : fallback;
    }

    public bool WriteFloatProperty(ulong obj, string propName, float value)
    {
        return TryGetProperty(obj, propName, out var prop)
            && _mem.WriteFloat(obj + (ulong)prop.Offset, value);
    }

    public int ReadIntProperty(ulong obj, string propName, int fallback = 0)
    {
        return TryGetProperty(obj, propName, out var prop)
            ? _mem.ReadInt32(obj + (ulong)prop.Offset)
            : fallback;
    }

    public bool WriteIntProperty(ulong obj, string propName, int value)
    {
        return TryGetProperty(obj, propName, out var prop)
            && _mem.WriteInt32(obj + (ulong)prop.Offset, value);
    }

    public byte ReadByteProperty(ulong obj, string propName, byte fallback = 0)
    {
        return TryGetProperty(obj, propName, out var prop)
            ? _mem.ReadByte(obj + (ulong)prop.Offset)
            : fallback;
    }

    public bool WriteByteProperty(ulong obj, string propName, byte value)
    {
        return TryGetProperty(obj, propName, out var prop)
            && _mem.WriteByte(obj + (ulong)prop.Offset, value);
    }

    public bool ReadBoolProperty(ulong obj, string propName, bool fallback = false)
    {
        if (!TryGetProperty(obj, propName, out var prop))
            return fallback;
        return _mem.ReadBoolBit(obj + (ulong)prop.Offset + prop.BoolByteOffset, prop.BoolByteMask);
    }

    public bool WriteBoolProperty(ulong obj, string propName, bool value)
    {
        if (!TryGetProperty(obj, propName, out var prop))
            return false;
        return _mem.WriteBoolBit(obj + (ulong)prop.Offset + prop.BoolByteOffset, prop.BoolByteMask, value);
    }

    public ulong GetGWorld() => _mem.ReadUInt64(GWorldPtrAddr);

    public ulong GetClassDefaultObject(ulong uclass)
        => ProcessMemory.IsValidPointer(uclass) ? _mem.ReadUInt64(uclass + UClassDefaultObjectOffset) : 0;

    public ulong FindUFunction(ulong obj, string functionName)
    {
        ulong cls = GetObjectClass(obj);
        int classGuard = 0;
        while (ProcessMemory.IsValidPointer(cls) && classGuard++ < 32)
        {
            ulong child = _mem.ReadUInt64(cls + UStructChildrenOffset);
            int childGuard = 0;
            while (ProcessMemory.IsValidPointer(child) && childGuard++ < 512)
            {
                if (GetObjectBaseName(child) == functionName && GetObjectClassName(child) == "Function")
                    return child;
                child = _mem.ReadUInt64(child + UFieldNextOffset);
            }
            cls = _mem.ReadUInt64(cls + UStructSuperOffset);
        }
        return 0;
    }

    /// <summary>
    /// Resolves BlueprintGeneratedClass pointers by name from GObjects (cached per attach).
    /// </summary>
    public ulong ResolveClassByName(string className)
    {
        if (_knownClassPtrs.TryGetValue(className, out ulong cached) && ProcessMemory.IsValidPointer(cached))
            return cached;

        var wanted = new HashSet<string>(StringComparer.Ordinal) { className };
        var empty = new Dictionary<string, List<ulong>>(StringComparer.Ordinal);
        ScanGObjectsForClassesAndInstances(wanted, empty, resolveClassesOnly: true);
        return _knownClassPtrs.GetValueOrDefault(className, 0UL);
    }

    public void PreloadClassNames(IEnumerable<string> classNames)
    {
        var wanted = new HashSet<string>(classNames, StringComparer.Ordinal);
        if (wanted.All(n => _knownClassPtrs.ContainsKey(n)))
            return;

        var empty = new Dictionary<string, List<ulong>>(StringComparer.Ordinal);
        ScanGObjectsForClassesAndInstances(wanted, empty, resolveClassesOnly: true);
    }

    /// <summary>
    /// Bulk-scans FUObjectArray chunks (only ~6 RPM calls total) to find UClass pointers by name
    /// or live instances matching target UClass pointers.
    /// </summary>
    public void ScanGObjectsForClassesAndInstances(
        HashSet<string> classNamesToResolve,
        Dictionary<string, List<ulong>> instancesByClassName,
        bool resolveClassesOnly = false)
    {
        ulong chunksPtr = _mem.ReadUInt64(GObjectsAddr);
        int numElements = _mem.ReadInt32(GObjectsAddr + 0x14);
        if (!ProcessMemory.IsValidPointer(chunksPtr) || numElements <= 0 || numElements > 3_000_000)
            return;

        int numChunks = (numElements + ElementsPerChunk - 1) / ElementsPerChunk;
        ulong[] chunkAddrs = new ulong[numChunks];
        byte[]? chunkPtrBytes = _mem.ReadBytes(chunksPtr, numChunks * 8);
        if (chunkPtrBytes is null)
            return;

        for (int c = 0; c < numChunks; c++)
            chunkAddrs[c] = BinaryPrimitives.ReadUInt64LittleEndian(chunkPtrBytes.AsSpan(c * 8));

        // Build reverse lookup for already-resolved target classes
        var targetClassLookup = new Dictionary<ulong, string>();
        if (!resolveClassesOnly)
        {
            foreach (var key in instancesByClassName.Keys)
            {
                if (_knownClassPtrs.TryGetValue(key, out ulong ptr) && ptr != 0)
                    targetClassLookup[ptr] = key;
            }
        }

        bool needClassResolution = classNamesToResolve.Any(n => !_knownClassPtrs.ContainsKey(n));
        if (!needClassResolution && (resolveClassesOnly || targetClassLookup.Count == 0))
            return;

        ulong uclassClassPtr = _knownClassPtrs.GetValueOrDefault("Class");
        ulong bpClassPtr = _knownClassPtrs.GetValueOrDefault("BlueprintGeneratedClass");
        ulong pkgClassPtr = _knownClassPtrs.GetValueOrDefault("Package");

        byte[] chunkBuf = new byte[ElementsPerChunk * FUObjectItemSize];

        for (int c = 0; c < numChunks; c++)
        {
            ulong chunk = chunkAddrs[c];
            if (!ProcessMemory.IsValidPointer(chunk))
                continue;

            int countInChunk = Math.Min(ElementsPerChunk, numElements - c * ElementsPerChunk);
            int byteLen = countInChunk * FUObjectItemSize;
            if (!_mem.ReadBytes(chunk, chunkBuf, byteLen))
                continue;

            for (int i = 0; i < countInChunk; i++)
            {
                ulong obj = BinaryPrimitives.ReadUInt64LittleEndian(chunkBuf.AsSpan(i * FUObjectItemSize));
                if (!ProcessMemory.IsValidPointer(obj))
                    continue;

                int itemFlags = BinaryPrimitives.ReadInt32LittleEndian(chunkBuf.AsSpan(i * FUObjectItemSize + 8));
                if ((itemFlags & 0x20000000) != 0) // PendingKill / Unreachable
                    continue;

                ulong objClass = _mem.ReadUInt64(obj + UObjectClassOffset);
                if (!ProcessMemory.IsValidPointer(objClass))
                    continue;

                // Resolve UClass pointers when needed
                if (needClassResolution)
                {
                    bool isClassObj = (uclassClassPtr != 0 && objClass == uclassClassPtr) ||
                                      (bpClassPtr != 0 && objClass == bpClassPtr);

                    if (!isClassObj && (uclassClassPtr == 0 || bpClassPtr == 0))
                    {
                        string cn = GetObjectClassName(obj);
                        if (cn == "Class")
                        {
                            uclassClassPtr = objClass;
                            _knownClassPtrs["Class"] = objClass;
                            isClassObj = true;
                        }
                        else if (cn == "BlueprintGeneratedClass")
                        {
                            bpClassPtr = objClass;
                            _knownClassPtrs["BlueprintGeneratedClass"] = objClass;
                            isClassObj = true;
                        }
                        else if (cn == "Package")
                        {
                            pkgClassPtr = objClass;
                            _knownClassPtrs["Package"] = objClass;
                        }
                    }

                    if (isClassObj)
                    {
                        string name = GetObjectBaseName(obj);
                        if (classNamesToResolve.Contains(name))
                        {
                            _knownClassPtrs[name] = obj;
                            if (!resolveClassesOnly && instancesByClassName.ContainsKey(name))
                                targetClassLookup[obj] = name;

                            if (classNamesToResolve.All(n => _knownClassPtrs.ContainsKey(n)))
                                needClassResolution = false;
                        }
                    }
                }

                // Collect live non-template instances
                if (!resolveClassesOnly && targetClassLookup.TryGetValue(objClass, out string? matchedClass))
                {
                    ulong outer = _mem.ReadUInt64(obj + UObjectOuterOffset);
                    ulong outerCls = ProcessMemory.IsValidPointer(outer) ? _mem.ReadUInt64(outer + UObjectClassOffset) : 0;
                    // Skip CDOs / Blueprint templates / Package defaults
                    if (outerCls == bpClassPtr || outerCls == pkgClassPtr || outerCls == uclassClassPtr)
                        continue;

                    string baseName = GetObjectBaseName(obj);
                    if (baseName.StartsWith("Default__", StringComparison.Ordinal) ||
                        baseName.EndsWith("_GEN_VARIABLE", StringComparison.Ordinal))
                        continue;

                    instancesByClassName[matchedClass].Add(obj);
                }
            }
        }
    }
}
