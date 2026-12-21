using System.Text.RegularExpressions;
using AstroneerTrainer.Services;

namespace AstroneerTrainer.Engine;

public enum TrackedItemCategory
{
    Resource = 0,
    Equipment = 1,
    Platform = 2,
    PriorityGear = 3,
    Ruby = 4,
    Corpse = 5,
    Waypoint = 6
}

public readonly record struct TracerItemSample(
    float WorldX,
    float WorldY,
    float WorldZ,
    float DistanceMeters,
    string DisplayName,
    TrackedItemCategory Category);

public sealed class TracerFrame
{
    public bool IsActive { get; init; }
    public uint GameProcessId { get; init; }
    public float CamX { get; init; }
    public float CamY { get; init; }
    public float CamZ { get; init; }
    public float Pitch { get; init; }
    public float Yaw { get; init; }
    public float Roll { get; init; }
    public float Fov { get; init; } = 90f;
    public float PawnX { get; init; }
    public float PawnY { get; init; }
    public float PawnZ { get; init; }
    public IReadOnlyList<TracerItemSample> Items { get; init; } = Array.Empty<TracerItemSample>();
}

internal sealed class ItemTracker
{
    private const int ULevelActorsOffset = 0x98;
    private const int DefaultComponentToWorldTransOffset = 0x1E0;

    private sealed record CachedTrackedItem(
        ulong ActorPtr,
        ulong RootCompPtr,
        string DisplayName,
        TrackedItemCategory Category,
        bool AllowAttached,
        int HiddenOffset,
        byte HiddenMask,
        int AttachParentOffset,
        int C2WTransOffset);

    private sealed record CameraSnapshot(
        bool IsValid,
        uint ProcessId,
        ulong CameraPovAddr,
        ulong PawnRootPtr,
        ulong OwnPawnPtr,
        ulong OwnBackpackPtr,
        int C2WTransOffset);

    private readonly ProcessMemory _mem;
    private readonly UE4Reflection _ue;
    private readonly Dictionary<ulong, bool> _physicalItemClassCache = new();
    private readonly Dictionary<ulong, bool> _platformClassCache = new();
    private readonly Dictionary<string, (string Name, TrackedItemCategory Cat)> _displayNameMap;

    private ulong _physicalItemClassPtr;
    private ulong _breadboardBaseClassPtr;
    private int _c2wTransOffset = DefaultComponentToWorldTransOffset;
    private ulong _probedRootClass;

    // Lock-free snapshots published by engine worker thread and consumed by 60 FPS overlay
    private volatile CameraSnapshot _camera = new(false, 0, 0, 0, 0, 0, DefaultComponentToWorldTransOffset);
    private volatile CachedTrackedItem[] _items = Array.Empty<CachedTrackedItem>();

    public ItemTracker(ProcessMemory mem, UE4Reflection ue)
    {
        _mem = mem;
        _ue = ue;
        _displayNameMap = BuildDisplayNameMap();
    }

    public void Reset()
    {
        _camera = new(false, 0, 0, 0, 0, 0, DefaultComponentToWorldTransOffset);
        _items = Array.Empty<CachedTrackedItem>();
        _physicalItemClassCache.Clear();
        _platformClassCache.Clear();
        _physicalItemClassPtr = 0;
        _breadboardBaseClassPtr = 0;
        _probedRootClass = 0;
        _c2wTransOffset = DefaultComponentToWorldTransOffset;
    }

    /// <summary>
    /// Refreshes camera pointer and loose world items from PersistentLevel.Actors.
    /// Must be called on the cheat engine worker thread under its sync lock.
    /// </summary>
    public void RefreshCache(ulong world, ulong playerController, ulong pawn, ulong backpackActor, bool scanItems)
    {
        if (!_mem.IsAttached || !ProcessMemory.IsValidPointer(world) ||
            !ProcessMemory.IsValidPointer(playerController) || !ProcessMemory.IsValidPointer(pawn))
        {
            _camera = new(false, 0, 0, 0, 0, 0, DefaultComponentToWorldTransOffset);
            _items = Array.Empty<CachedTrackedItem>();
            return;
        }

        ulong pawnRoot = _ue.ReadObjectProperty(pawn, "RootComponent");
        if (ProcessMemory.IsValidPointer(pawnRoot))
        {
            ProbeComponentToWorldOffset(pawnRoot);
        }

        // Resolve PlayerCameraManager -> CameraCachePrivate -> POV (+0x10)
        ulong camPovAddr = 0;
        ulong camMgr = _ue.ReadObjectProperty(playerController, "PlayerCameraManager");
        if (ProcessMemory.IsValidPointer(camMgr))
        {
            if (_ue.TryGetProperty(camMgr, "CameraCachePrivate", out var cacheProp) ||
                _ue.TryGetProperty(camMgr, "CameraCache", out cacheProp))
            {
                camPovAddr = camMgr + (ulong)cacheProp.Offset + 0x10UL;
            }
        }

        bool camOk = ProcessMemory.IsValidPointer(camPovAddr) && ProcessMemory.IsValidPointer(pawnRoot);
        _camera = new CameraSnapshot(camOk, _mem.ProcessId, camPovAddr, pawnRoot, pawn, backpackActor, _c2wTransOffset);

        if (!camOk)
        {
            _items = Array.Empty<CachedTrackedItem>();
            return;
        }

        if (!scanItems)
            return;

        ulong persistentLevel = _ue.ReadObjectProperty(world, "PersistentLevel");
        if (!ProcessMemory.IsValidPointer(persistentLevel))
            return;

        ulong actorsData = _mem.ReadUInt64(persistentLevel + ULevelActorsOffset);
        int actorsCount = _mem.ReadInt32(persistentLevel + ULevelActorsOffset + 8);
        if (!ProcessMemory.IsValidPointer(actorsData) || actorsCount <= 0 || actorsCount > 200_000)
            return;

        byte[]? rawPtrs = _mem.ReadBytes(actorsData, actorsCount * 8);
        if (rawPtrs is null)
            return;

        // Resolve base actor/component property offsets once from Pawn
        if (!_ue.TryGetProperty(pawn, "bHidden", out var hiddenProp))
            return;
        if (!_ue.TryGetProperty(pawn, "RootComponent", out var rootProp))
            return;
        if (!_ue.TryGetProperty(pawnRoot, "AttachParent", out var attachProp))
            return;

        int hiddenOffset = hiddenProp.Offset + hiddenProp.BoolByteOffset;
        byte hiddenMask = hiddenProp.BoolByteMask;
        int rootOffset = rootProp.Offset;
        int attachOffset = attachProp.Offset;

        var results = new List<CachedTrackedItem>(64);

        for (int i = 0; i < actorsCount; i++)
        {
            ulong actor = BitConverter.ToUInt64(rawPtrs, i * 8);
            if (!ProcessMemory.IsValidPointer(actor) || actor == pawn || actor == backpackActor)
                continue;

            ulong cls = _ue.GetObjectClass(actor);
            if (!ProcessMemory.IsValidPointer(cls))
                continue;

            string clsName = _ue.GetObjectClassName(actor);
            if (string.IsNullOrEmpty(clsName))
                continue;

            bool isCorpse = clsName.Contains("AstroCorpse", StringComparison.OrdinalIgnoreCase);
            bool isRuby = !isCorpse && clsName.Contains("Ruby", StringComparison.OrdinalIgnoreCase);
            bool isPlatform = !isCorpse && !isRuby && IsPlatformClass(cls, clsName);
            bool isPhysItem = !isCorpse && (isRuby || isPlatform || IsPhysicalItemClass(cls));
            if (!isCorpse && !isPhysItem)
                continue;

            if (ShouldIgnoreActorClass(clsName))
                continue;

            // Skip hidden/pooled actors
            byte hiddenByte = _mem.ReadByte(actor + (ulong)hiddenOffset);
            if ((hiddenByte & hiddenMask) != 0)
                continue;

            ulong rootComp = _mem.ReadUInt64(actor + (ulong)rootOffset);
            if (!ProcessMemory.IsValidPointer(rootComp))
                continue;

            // Loose items require AttachParent == 0; Ruby & Platforms are ALSO tracked when placed/snapped
            // onto a platform or anchored to terrain (skipping only items on your own Backpack/Pawn)
            bool allowAttached = isCorpse || isRuby || isPlatform;
            ulong attachParent = _mem.ReadUInt64(rootComp + (ulong)attachOffset);
            if (ProcessMemory.IsValidPointer(attachParent))
            {
                if (!allowAttached)
                    continue;

                ulong apOuter = _mem.ReadUInt64(attachParent + 0x20); // UObject::OuterPrivate
                if (apOuter == pawn || apOuter == backpackActor)
                    continue;
            }

            string itemTypeName = isCorpse ? "AstroCorpse_C" : ReadItemTypeName(actor);
            var (displayName, category) = ResolveDisplayNameAndCategory(clsName, itemTypeName, isCorpse, isRuby, isPlatform);

            results.Add(new CachedTrackedItem(
                actor,
                rootComp,
                displayName,
                category,
                allowAttached,
                hiddenOffset,
                hiddenMask,
                attachOffset,
                _c2wTransOffset));
        }

        _items = results.ToArray();
    }

    public bool TryGetCurrentPawnPosition(out float x, out float y, out float z)
    {
        x = y = z = 0f;
        CameraSnapshot cam = _camera;
        if (!cam.IsValid || !_mem.IsAttached)
            return false;

        byte[]? pawnBytes = _mem.ReadBytes(cam.PawnRootPtr + (ulong)cam.C2WTransOffset, 12);
        if (pawnBytes is null)
            return false;

        x = BitConverter.ToSingle(pawnBytes, 0);
        y = BitConverter.ToSingle(pawnBytes, 4);
        z = BitConverter.ToSingle(pawnBytes, 8);
        return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);
    }

    /// <summary>
    /// Ultra-fast 60 FPS read-only sampler. Reads camera POV and current positions of cached items.
    /// Safe to call from UI/Overlay thread without locking the cheat engine.
    /// </summary>
    public TracerFrame SampleFrame(
        bool showResources,
        bool showPlatformsAndRuby,
        float maxDistanceMeters,
        IReadOnlyList<PinnedWaypoint>? waypoints = null)
    {
        CameraSnapshot cam = _camera;
        if (!cam.IsValid || !_mem.IsAttached)
            return new TracerFrame { IsActive = false };

        byte[]? povBytes = _mem.ReadBytes(cam.CameraPovAddr, 28);
        byte[]? pawnBytes = _mem.ReadBytes(cam.PawnRootPtr + (ulong)cam.C2WTransOffset, 12);
        if (povBytes is null || pawnBytes is null)
            return new TracerFrame { IsActive = false };

        float camX = BitConverter.ToSingle(povBytes, 0);
        float camY = BitConverter.ToSingle(povBytes, 4);
        float camZ = BitConverter.ToSingle(povBytes, 8);
        float pitch = BitConverter.ToSingle(povBytes, 12);
        float yaw = BitConverter.ToSingle(povBytes, 16);
        float roll = BitConverter.ToSingle(povBytes, 20);
        float fov = BitConverter.ToSingle(povBytes, 24);

        if (!float.IsFinite(camX) || !float.IsFinite(pitch) || !float.IsFinite(fov) || fov < 20f || fov > 160f)
            return new TracerFrame { IsActive = false };

        float pawnX = BitConverter.ToSingle(pawnBytes, 0);
        float pawnY = BitConverter.ToSingle(pawnBytes, 4);
        float pawnZ = BitConverter.ToSingle(pawnBytes, 8);
        if (!float.IsFinite(pawnX) || !float.IsFinite(pawnY) || !float.IsFinite(pawnZ))
            return new TracerFrame { IsActive = false };

        CachedTrackedItem[] snapshot = _items;
        var samples = new List<TracerItemSample>(snapshot.Length);

        foreach (CachedTrackedItem item in snapshot)
        {
            if (item.Category == TrackedItemCategory.Resource && !showResources)
                continue;
            if ((item.Category == TrackedItemCategory.Platform || item.Category == TrackedItemCategory.Ruby) && !showPlatformsAndRuby)
                continue;

            // Live-verify item wasn't just picked up or hidden since the last 350ms actor scan
            byte hb = _mem.ReadByte(item.ActorPtr + (ulong)item.HiddenOffset);
            if ((hb & item.HiddenMask) != 0)
                continue;

            ulong ap = _mem.ReadUInt64(item.RootCompPtr + (ulong)item.AttachParentOffset);
            if (ProcessMemory.IsValidPointer(ap))
            {
                if (!item.AllowAttached)
                    continue;

                ulong apOuter = _mem.ReadUInt64(ap + 0x20);
                if (apOuter == cam.OwnPawnPtr || apOuter == cam.OwnBackpackPtr)
                    continue;
            }

            byte[]? posBytes = _mem.ReadBytes(item.RootCompPtr + (ulong)item.C2WTransOffset, 12);
            if (posBytes is null)
                continue;

            float ix = BitConverter.ToSingle(posBytes, 0);
            float iy = BitConverter.ToSingle(posBytes, 4);
            float iz = BitConverter.ToSingle(posBytes, 8);
            if (!float.IsFinite(ix) || !float.IsFinite(iy) || !float.IsFinite(iz))
                continue;

            // Filter pooled/uninitialized origin stubs at exact (0, 0, 0)
            if (MathF.Abs(ix) < 1f && MathF.Abs(iy) < 1f && MathF.Abs(iz) < 1f)
                continue;

            float dx = ix - pawnX;
            float dy = iy - pawnY;
            float dz = iz - pawnZ;
            float distMeters = MathF.Sqrt(dx * dx + dy * dy + dz * dz) / 100f;

            float effectiveLimit = item.Category switch
            {
                TrackedItemCategory.Corpse => 2500f,
                TrackedItemCategory.Ruby => 2500f,
                TrackedItemCategory.Platform => 2500f,
                TrackedItemCategory.PriorityGear => MathF.Max(maxDistanceMeters, 400f),
                _ => maxDistanceMeters
            };

            if (distMeters > effectiveLimit)
                continue;

            samples.Add(new TracerItemSample(ix, iy, iz, distMeters, item.DisplayName, item.Category));
        }

        // Append user-pinned 3D waypoints on the same planet (within 3000m)
        if (waypoints is not null)
        {
            foreach (PinnedWaypoint wp in waypoints)
            {
                float dx = wp.X - pawnX;
                float dy = wp.Y - pawnY;
                float dz = wp.Z - pawnZ;
                float distMeters = MathF.Sqrt(dx * dx + dy * dy + dz * dz) / 100f;
                if (distMeters <= 3000f)
                {
                    samples.Add(new TracerItemSample(
                        wp.X,
                        wp.Y,
                        wp.Z,
                        distMeters,
                        string.IsNullOrWhiteSpace(wp.Label) ? "İşaretli Konum" : wp.Label,
                        TrackedItemCategory.Waypoint));
                }
            }
        }

        // Draw farther items first so closer/priority items render crisply on top
        samples.Sort((a, b) =>
        {
            int catCmp = a.Category.CompareTo(b.Category);
            return catCmp != 0 ? catCmp : b.DistanceMeters.CompareTo(a.DistanceMeters);
        });

        return new TracerFrame
        {
            IsActive = true,
            GameProcessId = cam.ProcessId,
            CamX = camX,
            CamY = camY,
            CamZ = camZ,
            Pitch = pitch,
            Yaw = yaw,
            Roll = roll,
            Fov = fov,
            PawnX = pawnX,
            PawnY = pawnY,
            PawnZ = pawnZ,
            Items = samples
        };
    }

    private void ProbeComponentToWorldOffset(ulong pawnRoot)
    {
        ulong rootCls = _ue.GetObjectClass(pawnRoot);
        if (rootCls == _probedRootClass)
            return;

        _probedRootClass = rootCls;
        _c2wTransOffset = DefaultComponentToWorldTransOffset;

        if (!_ue.TryGetProperty(pawnRoot, "RelativeLocation", out var relProp))
            return;

        byte[]? relBytes = _mem.ReadBytes(pawnRoot + (ulong)relProp.Offset, 12);
        byte[]? block = _mem.ReadBytes(pawnRoot, 0x260);
        if (relBytes is null || block is null)
            return;

        float rx = BitConverter.ToSingle(relBytes, 0);
        float ry = BitConverter.ToSingle(relBytes, 4);
        float rz = BitConverter.ToSingle(relBytes, 8);
        if (MathF.Abs(rx) + MathF.Abs(ry) + MathF.Abs(rz) < 10f)
            return;

        // ComponentToWorld is an FTransform (Rotation quat + Translation + Scale3D) around +0x1C0..+0x220
        for (int off = 0x1A0; off <= 0x240; off += 4)
        {
            if (off == relProp.Offset)
                continue;
            float x = BitConverter.ToSingle(block, off);
            float y = BitConverter.ToSingle(block, off + 4);
            float z = BitConverter.ToSingle(block, off + 8);
            if (MathF.Abs(x - rx) < 1f && MathF.Abs(y - ry) < 1f && MathF.Abs(z - rz) < 1f)
            {
                _c2wTransOffset = off;
                return;
            }
        }
    }

    private bool IsPhysicalItemClass(ulong cls)
    {
        if (_physicalItemClassCache.TryGetValue(cls, out bool cached))
            return cached;

        if (_physicalItemClassPtr == 0)
            _physicalItemClassPtr = _ue.ResolveClassByName("PhysicalItem");

        bool result = false;
        ulong cur = cls;
        int guard = 0;
        while (ProcessMemory.IsValidPointer(cur) && guard++ < 28)
        {
            if (_physicalItemClassPtr != 0 && cur == _physicalItemClassPtr)
            {
                result = true;
                break;
            }

            if (_ue.GetObjectBaseName(cur) == "PhysicalItem")
            {
                _physicalItemClassPtr = cur;
                result = true;
                break;
            }

            cur = _mem.ReadUInt64(cur + 0x40); // UStruct::SuperStruct
        }

        _physicalItemClassCache[cls] = result;
        return result;
    }

    private bool IsPlatformClass(ulong cls, string clsName)
    {
        if (clsName.StartsWith("ModernPOI_", StringComparison.OrdinalIgnoreCase) ||
            clsName.Contains("POI_", StringComparison.OrdinalIgnoreCase))
            return false;

        if (_platformClassCache.TryGetValue(cls, out bool cached))
            return cached;

        if (_breadboardBaseClassPtr == 0)
            _breadboardBaseClassPtr = _ue.ResolveClassByName("Breadboard_BASE_C");

        bool result = false;
        ulong cur = cls;
        int guard = 0;
        while (ProcessMemory.IsValidPointer(cur) && guard++ < 20)
        {
            if (_breadboardBaseClassPtr != 0 && cur == _breadboardBaseClassPtr)
            {
                result = true;
                break;
            }

            string baseName = _ue.GetObjectBaseName(cur);
            if (baseName == "Breadboard_BASE_C")
            {
                _breadboardBaseClassPtr = cur;
                result = true;
                break;
            }

            cur = _mem.ReadUInt64(cur + 0x40);
        }

        _platformClassCache[cls] = result;
        return result;
    }

    private static bool ShouldIgnoreActorClass(string clsName)
    {
        return clsName.Contains("ReroutePlacementHelper", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("BackpackCameraRig", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("BackpackCatalog", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("Printhead_Backpack", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("MissionsControlPanel", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("Beacon_Buddy", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("Beacon_Corpse", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("TetherPost", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("Tether_Post", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("Cable", StringComparison.OrdinalIgnoreCase)
            || clsName.Contains("Debris", StringComparison.OrdinalIgnoreCase)
            || clsName.StartsWith("ModernPOI_", StringComparison.OrdinalIgnoreCase)
            || clsName.StartsWith("Researchable_", StringComparison.OrdinalIgnoreCase)
            || clsName.StartsWith("Research_T2Static", StringComparison.OrdinalIgnoreCase);
    }

    private string ReadItemTypeName(ulong actor)
    {
        ulong ic = _ue.ReadObjectProperty(actor, "ItemComponent");
        if (!ProcessMemory.IsValidPointer(ic))
            return string.Empty;

        ulong itemType = _ue.ReadObjectProperty(ic, "ItemType");
        return ProcessMemory.IsValidPointer(itemType) ? _ue.GetObjectBaseName(itemType) : string.Empty;
    }

    private (string DisplayName, TrackedItemCategory Category) ResolveDisplayNameAndCategory(
        string clsName, string itemTypeName, bool isCorpse, bool isRuby, bool isPlatform)
    {
        if (isCorpse)
            return ("Ceset / Sırt Çantası", TrackedItemCategory.Corpse);

        if (isRuby || itemTypeName.Contains("Ruby", StringComparison.OrdinalIgnoreCase))
            return ("Ruby", TrackedItemCategory.Ruby);

        if (!string.IsNullOrEmpty(itemTypeName) && _displayNameMap.TryGetValue(itemTypeName, out var byType))
            return isPlatform ? (byType.Name, TrackedItemCategory.Platform) : byType;

        if (_displayNameMap.TryGetValue(clsName, out var byCls))
            return isPlatform ? (byCls.Name, TrackedItemCategory.Platform) : byCls;

        if (isPlatform)
        {
            if (clsName.Contains("T2", StringComparison.OrdinalIgnoreCase) || clsName.Contains("Tier2", StringComparison.OrdinalIgnoreCase))
                return ("Orta Platform", TrackedItemCategory.Platform);
            if (clsName.Contains("T3", StringComparison.OrdinalIgnoreCase) || clsName.Contains("Tier3", StringComparison.OrdinalIgnoreCase))
                return ("Büyük Platform", TrackedItemCategory.Platform);
            if (clsName.Contains("T4", StringComparison.OrdinalIgnoreCase))
                return ("XL Platform", TrackedItemCategory.Platform);
            return ("Platform", TrackedItemCategory.Platform);
        }

        // Pattern-based fallback classification
        string probe = $"{itemTypeName} {clsName}";
        if (probe.Contains("Jetpack", StringComparison.OrdinalIgnoreCase) ||
            probe.Contains("Jumpjet", StringComparison.OrdinalIgnoreCase) ||
            probe.Contains("Hoverboard", StringComparison.OrdinalIgnoreCase) ||
            probe.Contains("RTG", StringComparison.OrdinalIgnoreCase) ||
            probe.Contains("Oxygenator", StringComparison.OrdinalIgnoreCase) ||
            probe.Contains("Terrarium", StringComparison.OrdinalIgnoreCase) ||
            probe.Contains("Triptych", StringComparison.OrdinalIgnoreCase))
        {
            return (PrettifyClassName(string.IsNullOrEmpty(itemTypeName) ? clsName : itemTypeName), TrackedItemCategory.PriorityGear);
        }

        if (clsName.StartsWith("ResourceNugget", StringComparison.OrdinalIgnoreCase))
        {
            return (PrettifyClassName(string.IsNullOrEmpty(itemTypeName) ? clsName : itemTypeName), TrackedItemCategory.Resource);
        }

        return (PrettifyClassName(string.IsNullOrEmpty(itemTypeName) ? clsName : itemTypeName), TrackedItemCategory.Equipment);
    }

    private static string PrettifyClassName(string raw)
    {
        string s = raw;
        if (s.EndsWith("_IT_C", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        else if (s.EndsWith("_BP_C", StringComparison.OrdinalIgnoreCase)) s = s[..^5];
        else if (s.EndsWith("_C", StringComparison.OrdinalIgnoreCase)) s = s[..^2];
        s = s.Replace('_', ' ').Trim();
        s = Regex.Replace(s, @"\s+", " ");
        return string.IsNullOrEmpty(s) ? "Eşya" : s;
    }

    private static Dictionary<string, (string Name, TrackedItemCategory Cat)> BuildDisplayNameMap()
    {
        var map = new Dictionary<string, (string, TrackedItemCategory)>(StringComparer.OrdinalIgnoreCase);

        foreach (var r in CatalogData.Resources)
        {
            string shortName = r.DisplayName.Split(" (")[0];
            var cat = r.ItemTypeClass.Equals("Fuel_C", StringComparison.OrdinalIgnoreCase)
                ? TrackedItemCategory.Equipment
                : TrackedItemCategory.Resource;
            map[r.ItemTypeClass] = (shortName, cat);
        }

        foreach (var it in CatalogData.Items)
        {
            string shortName = it.DisplayName.Split(" (")[0];
            var cat = it.ItemTypeClass.Contains("Jetpack", StringComparison.OrdinalIgnoreCase)
                   || it.ItemTypeClass.Contains("Hoverboard", StringComparison.OrdinalIgnoreCase)
                   || it.ItemTypeClass.Contains("Jumpjet", StringComparison.OrdinalIgnoreCase)
                   || it.ItemTypeClass.Contains("RTG", StringComparison.OrdinalIgnoreCase)
                   || it.ItemTypeClass.Contains("Oxygenator", StringComparison.OrdinalIgnoreCase)
                ? TrackedItemCategory.PriorityGear
                : TrackedItemCategory.Equipment;
            map[it.ItemTypeClass] = (shortName, cat);
        }

        // Common actor classes / ItemTypes not already in spawn catalog
        map["HydrazineJetpack_BP_C"] = ("Hidrazin Jetpack", TrackedItemCategory.PriorityGear);
        map["Hoverboard_BP_C"] = ("Hoverboard", TrackedItemCategory.PriorityGear);
        map["Generator_Small_C"] = ("Küçük Jeneratör", TrackedItemCategory.Equipment);
        map["Generator_Medium_C"] = ("Orta Jeneratör", TrackedItemCategory.Equipment);
        map["LiquidCanister_C"] = ("Toprak Tenekesi", TrackedItemCategory.Equipment);
        map["ResourceCanister_Reusable_C"] = ("Toprak Tenekesi", TrackedItemCategory.Equipment);
        map["ConsumableLiquidCanister_C"] = ("Hidrazin Tüpü", TrackedItemCategory.Equipment);
        map["ConsumableGasCanister_C"] = ("Gaz Tüpü", TrackedItemCategory.Equipment);
        map["Augment_HardTerrain_1_C"] = ("Matkap Modu 1", TrackedItemCategory.Equipment);
        map["Augment_HardTerrain_2_C"] = ("Matkap Modu 2", TrackedItemCategory.Equipment);
        map["Solar_Small_C"] = ("Küçük Güneş Paneli", TrackedItemCategory.Equipment);
        map["Solar_Medium_C"] = ("Orta Güneş Paneli", TrackedItemCategory.Equipment);
        map["Wind_Small_C"] = ("Küçük Rüzgar Türbini", TrackedItemCategory.Equipment);
        map["Wind_Medium_C"] = ("Orta Rüzgar Türbini", TrackedItemCategory.Equipment);
        map["Battery_Medium_C"] = ("Orta Batarya", TrackedItemCategory.Equipment);
        map["Beacon_Small_Item_C"] = ("İşaret Fişeği", TrackedItemCategory.Equipment);
        map["Floodlight_C"] = ("Projektör", TrackedItemCategory.Equipment);
        map["SmallCamera_C"] = ("Kamera", TrackedItemCategory.Equipment);
        map["Horn_Small_C"] = ("Korna", TrackedItemCategory.Equipment);

        // Ruby & Oyuncu Platformları (Orta / Büyük / XL / Halka)
        map["Ruby_Base_BP_C"] = ("Ruby", TrackedItemCategory.Ruby);
        map["Ruby_IT_C"] = ("Ruby", TrackedItemCategory.Ruby);
        map["Platform_Standard_T2x1_P4_C"] = ("Orta Platform A", TrackedItemCategory.Platform);
        map["Platform_Standard_T2x1x2_P4_C"] = ("Orta Platform B", TrackedItemCategory.Platform);
        map["Platform_Standard_T2x1x2_IT_C"] = ("Orta Platform B", TrackedItemCategory.Platform);
        map["Platform_Standard_T2x1_P3_BP_C"] = ("Orta Platform C", TrackedItemCategory.Platform);
        map["Platform_Standard_T2x1_P3_IT_C"] = ("Orta Platform C", TrackedItemCategory.Platform);
        map["Platform_Standard_T2x10_P4_C"] = ("Orta T Platform", TrackedItemCategory.Platform);
        map["Breadboard_T2_Starter_C"] = ("Orta Platform", TrackedItemCategory.Platform);
        map["Breadboard_Tier2_C"] = ("Orta Platform", TrackedItemCategory.Platform);
        map["Breadboard_Tier2_Starter_C"] = ("Orta Platform", TrackedItemCategory.Platform);
        map["Breadboard_T3_C"] = ("Büyük Platform A", TrackedItemCategory.Platform);
        map["Breadboard_Tier3_C"] = ("Büyük Platform A", TrackedItemCategory.Platform);
        map["Platform_Standard_T3x1_P4_C"] = ("Büyük Platform A", TrackedItemCategory.Platform);
        map["Platform_Standard_T3x1x2_P4_C"] = ("Büyük Platform B", TrackedItemCategory.Platform);
        map["Platform_Standard_T3x1x2_IT_C"] = ("Büyük Platform B", TrackedItemCategory.Platform);
        map["Platform_Standard_T3x1_T1x20_P4_C"] = ("Büyük Platform C", TrackedItemCategory.Platform);
        map["Platform_Standard_T4x1_P8_C"] = ("XL Platform A", TrackedItemCategory.Platform);
        map["Platform_Standard_T4x1_T3x2_P4_C"] = ("XL Platform B", TrackedItemCategory.Platform);
        map["Platform_Standard_T1x64_C"] = ("Figür Platformu", TrackedItemCategory.Platform);
        map["Platform_Ring_t1x6_p2_C"] = ("Halka Platform", TrackedItemCategory.Platform);
        map["Platform_Ring_t1x6_p4_C"] = ("Halka Platform", TrackedItemCategory.Platform);
        map["Platform_Ring_t2x3_t1x3_p3_C"] = ("Orta Halka Platform", TrackedItemCategory.Platform);
        map["Platform_Ring_t2x3_t1x3_p3_IT_C"] = ("Orta Halka Platform", TrackedItemCategory.Platform);
        map["Platform_Ring_t2x6_t1x6_p3_C"] = ("Büyük Halka Platform", TrackedItemCategory.Platform);
        map["Platform_Ring_t2x6_t1x6_p3_IT_C"] = ("Büyük Halka Platform", TrackedItemCategory.Platform);
        map["PackagedItem_T1_C"] = ("Paketlenmiş Eşya", TrackedItemCategory.Equipment);
        map["PackagedItem_T2_C"] = ("Paketlenmiş Eşya", TrackedItemCategory.Equipment);
        map["PackagedItem_T3_C"] = ("Paketlenmiş Eşya", TrackedItemCategory.Equipment);
        map["PackagedItem_T4_C"] = ("Paketlenmiş Eşya", TrackedItemCategory.Equipment);

        return map;
    }
}
