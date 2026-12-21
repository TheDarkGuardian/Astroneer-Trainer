using System.Diagnostics;
using System.IO;
using AstroneerTrainer.Services;

namespace AstroneerTrainer.Engine;

public sealed class TrainerTelemetry
{
    public bool IsAttached { get; init; }
    public bool IsInWorld { get; init; }
    public bool IsAuthority { get; init; } = true;
    public int PlayerCount { get; init; } = 1;
    public uint ProcessId { get; init; }
    public string WorldName { get; init; } = string.Empty;
    public string GameVersion { get; init; } = string.Empty;
    public string ResolveMethod { get; init; } = string.Empty;
    public float BytesBalance { get; init; }
    public float OxygenPercent { get; init; }
    public float BatteryPercent { get; init; }
    public float HealthPercent { get; init; }
    public bool HasJetpack { get; init; }
    public int WorldPrintersFound { get; init; }
    public string StatusMessage { get; init; } = "Oyun bekleniyor...";
    public string? GameInstallDir { get; init; }
}

public sealed class CheatState
{
    // Oyuncu
    public bool UnlimitedHealth { get; set; }
    public bool UnlimitedOxygen { get; set; }
    public float OxygenUseMultiplier { get; set; } = 1.0f;
    public bool UnlimitedPower { get; set; }
    public bool NoFallDamage { get; set; }
    public bool UnlimitedJetpackFuel { get; set; }
    public bool UnlimitedBytes { get; set; }

    // Arazi Aracı
    public bool FastTerrainTool { get; set; }
    public float DigSpeedMultiplier { get; set; } = 3.0f;
    public float BrushSizeMultiplier { get; set; } = 1.5f;
    public float ToolRangeMultiplier { get; set; } = 2.0f;
    public bool IgnoreTerrainHardness { get; set; }

    // Oyun & Üretim
    public float GameSpeed { get; set; } = 1.0f;
    public float LightIntensityMultiplier { get; set; } = 1.0f;
    public bool FastBackpackCraft { get; set; }
    public bool FreeBackpackCraft { get; set; }
    public bool FreeAndFastWorldPrinters { get; set; }

    // Fizik & Hareket
    public bool SuperJump { get; set; }
    public float JumpMultiplier { get; set; } = 2.0f;
    public bool SuperSpeed { get; set; }
    public float WalkSpeedMultiplier { get; set; } = 2.0f;
    public float SprintSpeedMultiplier { get; set; } = 2.0f;
    public bool LowGravity { get; set; }
    public float GravityMultiplier { get; set; } = 0.35f;

    // Görsel İşaretleyici (Read-Only Overlay Tracer)
    public bool TracerEnabled { get; set; }
    public bool TracerShowLines { get; set; } = true;
    public bool TracerShowResources { get; set; } = true;
    public bool TracerShowPlatformsAndRuby { get; set; } = true;
    public float TracerMaxDistance { get; set; } = 150.0f;
}

public sealed class AstroneerCheatEngine : IDisposable
{
    private const string TargetProcessName = "Astro-Win64-Shipping.exe";

    // Clean verified unmodded defaults from DesignAstro_C / AstroCharacterMovement_GEN_VARIABLE / DeformTool
    private const float DefaultMaxSpeed = 850.0f;
    private const float DefaultMaxAcceleration = 5000.0f;
    private const float DefaultSprintMultiplier = 1.6f;
    private const float DefaultJumpImpulse = 900.0f;
    private const float DefaultGravity = 10.0f;
    private const float DefaultMinFallVel = 1650.0f;
    private const float DefaultMaxFallVel = 2950.0f;
    private const float DefaultDigIntensity = 0.5f;
    private const float DefaultBrushScale = 350.0f;
    private const float DefaultToolRange = 3500.0f;
    private const float DefaultLowPowerMult = 0.62f;
    private const float DefaultLightIntensity = 1.5f;
    private const float DefaultSpotAttenuation = 5500.0f;
    private const float DefaultBackpackPrintSpeed = 0.25f;
    private const int FullResourceUnitAmount = 138600;

    private readonly ProcessMemory _mem = new();
    private readonly UE4Reflection _ue;
    private readonly GameThreadInvoker _invoker;
    private readonly ItemTracker _itemTracker;
    private readonly object _sync = new();
    private CancellationTokenSource? _cts;
    private Task? _workerTask;

    // Live resolved pointers (re-validated every tick)
    private ulong _world;
    private ulong _worldSettings;
    private ulong _gameState;
    private ulong _playerController;
    private ulong _pawn;
    private ulong _moveComp;
    private ulong _backpack;
    private ulong _backpackPower;
    private ulong _backpackPrinter;
    private ulong _deformTool;
    private ulong _deformPower;
    private ulong _spotLight;
    private bool _isAuthority = true;
    private int _playerCount = 1;

    // Saved original 3 bytes of AstroGameState::IsFuelFreeCreative for clean single-player restore
    private byte[]? _origFuelFreeBytes;
    private bool _fuelFreeCodePatched;

    // Tracked previous states for clean restore on toggle-off
    private bool _prevUnlimitedHealth;
    private bool _prevUnlimitedOxygen;
    private bool _prevUnlimitedPower;
    private bool _prevNoFallDamage;
    private bool _prevUnlimitedFuel;
    private bool _prevFastTerrain;
    private bool _prevIgnoreHardness;
    private bool _prevFastBackpackCraft;
    private bool _prevFreeBackpackCraft;
    private bool _prevFreeWorldPrinters;
    private bool _prevSuperJump;
    private bool _prevSuperSpeed;
    private bool _prevLowGravity;
    private float _prevOxygenMult = 1.0f;
    private float _prevGameSpeed = 1.0f;
    private float _prevLightMult = 1.0f;
    private float _savedHardnessTier;

    // World object caches for FuelConsumers & Printers
    private DateTime _lastGObjectScanUtc = DateTime.MinValue;
    private DateTime _lastTracerScanUtc = DateTime.MinValue;
    private bool _prevTracerEnabled;
    private readonly Dictionary<ulong, float> _savedFuelRates = new();
    private readonly Dictionary<ulong, (bool reqRes, bool reqPow, float speed)> _savedPrinterStates = new();
    private List<ulong> _cachedFuelConsumers = new();
    private List<ulong> _cachedJetpacks = new();
    private List<ulong> _cachedWorldPrinters = new();
    private List<ulong> _cachedFuelItems = new();

    private readonly Queue<float> _pendingByteAdditions = new();
    private readonly Queue<(string DisplayName, string ItemTypeClass, int Count, bool Packaged)> _pendingSpawns = new();
    private bool _forceRescanGObjects;
    private string _gameVersion = string.Empty;
    private string? _gameInstallDir;

    public CheatState State { get; } = new();
    public event Action<TrainerTelemetry>? TelemetryUpdated;
    public event Action<bool, string>? SpawnCompleted;

    private volatile PinnedWaypoint[] _pinnedWaypoints = Array.Empty<PinnedWaypoint>();

    public AstroneerCheatEngine()
    {
        _ue = new UE4Reflection(_mem);
        _invoker = new GameThreadInvoker(_mem, _ue);
        _itemTracker = new ItemTracker(_mem, _ue);
    }

    public void SetPinnedWaypoints(IEnumerable<PinnedWaypoint> waypoints)
    {
        _pinnedWaypoints = waypoints.ToArray();
    }

    public bool TryGetCurrentPawnPosition(out float x, out float y, out float z)
    {
        if (_itemTracker.TryGetCurrentPawnPosition(out x, out y, out z))
            return true;

        lock (_sync)
        {
            x = y = z = 0f;
            if (!_mem.IsAttached || !ProcessMemory.IsValidPointer(_pawn))
                return false;
            ulong root = _ue.ReadObjectProperty(_pawn, "RootComponent");
            if (!ProcessMemory.IsValidPointer(root))
                return false;
            byte[]? b = _mem.ReadBytes(root + 0x1E0UL, 12);
            if (b is null) return false;
            x = BitConverter.ToSingle(b, 0);
            y = BitConverter.ToSingle(b, 4);
            z = BitConverter.ToSingle(b, 8);
            return float.IsFinite(x) && float.IsFinite(y) && float.IsFinite(z);
        }
    }

    public TracerFrame SampleTracerFrame()
    {
        if (!State.TracerEnabled)
            return new TracerFrame { IsActive = false };

        return _itemTracker.SampleFrame(
            State.TracerShowResources,
            State.TracerShowPlatformsAndRuby,
            Math.Clamp(State.TracerMaxDistance, 25f, 500f),
            _pinnedWaypoints);
    }

    public void Start()
    {
        if (_workerTask is not null)
            return;
        _cts = new CancellationTokenSource();
        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
    }

    public void QueueAddBytes(float amount)
    {
        lock (_sync)
        {
            _pendingByteAdditions.Enqueue(amount);
        }
    }

    public void QueueSpawn(string displayName, string itemTypeClass, int count = 1, bool packaged = false)
    {
        lock (_sync)
        {
            _pendingSpawns.Enqueue((displayName, itemTypeClass, Math.Clamp(count, 1, 10), packaged));
        }
    }

    public void RequestImmediateGObjectRescan()
    {
        lock (_sync)
        {
            _forceRescanGObjects = true;
        }
    }

    public void ForceReconnect()
    {
        lock (_sync)
        {
            _invoker.Unhook(writeBack: true);
            ResetTrackedObjects();
            _mem.Detach();
        }
    }

    public void DisableAllCheatsAndRestore()
    {
        lock (_sync)
        {
            State.UnlimitedHealth = false;
            State.UnlimitedOxygen = false;
            State.OxygenUseMultiplier = 1.0f;
            State.UnlimitedPower = false;
            State.NoFallDamage = false;
            State.UnlimitedJetpackFuel = false;
            State.UnlimitedBytes = false;
            State.FastTerrainTool = false;
            State.IgnoreTerrainHardness = false;
            State.GameSpeed = 1.0f;
            State.LightIntensityMultiplier = 1.0f;
            State.FastBackpackCraft = false;
            State.FreeBackpackCraft = false;
            State.FreeAndFastWorldPrinters = false;
            State.SuperJump = false;
            State.SuperSpeed = false;
            State.LowGravity = false;
            State.TracerEnabled = false;

            if (_mem.IsAttached && _ue.IsInitialized)
            {
                ApplyCheatsTick();
            }
        }
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                bool attached;
                lock (_sync)
                {
                    attached = EnsureAttached(out string attachMsg);
                    if (!attached)
                    {
                        EmitTelemetry(new TrainerTelemetry
                        {
                            IsAttached = false,
                            StatusMessage = attachMsg,
                            GameInstallDir = _gameInstallDir
                        });
                    }
                    else
                    {
                        ResolveLivePointers();
                        ApplyCheatsTick();
                        EmitTelemetry(BuildTelemetry());
                    }
                }

                await Task.Delay(attached ? 100 : 1200, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                EmitTelemetry(new TrainerTelemetry
                {
                    IsAttached = _mem.IsAttached,
                    StatusMessage = $"Hata: {ex.Message}",
                    GameInstallDir = _gameInstallDir
                });
                try { await Task.Delay(1000, ct); } catch { break; }
            }
        }
    }

    private bool EnsureAttached(out string message)
    {
        if (_mem.IsAttached && _ue.IsInitialized)
        {
            message = "Bağlı";
            return true;
        }

        ResetTrackedObjects();

        if (!_mem.Attach(TargetProcessName, out string err))
        {
            message = err == "Oyun işlemi bulunamadı."
                ? "Astroneer bekleniyor (Steam sürümü)..."
                : err;
            return false;
        }

        DetectGameMetadata();

        if (!_ue.Initialize(out string ueErr))
        {
            _mem.Detach();
            message = ueErr;
            return false;
        }

        _forceRescanGObjects = true;
        message = $"Bağlandı (PID {_mem.ProcessId})";
        return true;
    }

    private void DetectGameMetadata()
    {
        try
        {
            if (string.IsNullOrEmpty(_mem.ModulePath))
                return;

            // Astro\Binaries\Win64\Astro-Win64-Shipping.exe -> go up 3 dirs to game root
            DirectoryInfo? dir = new FileInfo(_mem.ModulePath).Directory?.Parent?.Parent?.Parent;
            if (dir is not null && dir.Exists)
            {
                _gameInstallDir = dir.FullName;
                string buildVer = Path.Combine(dir.FullName, "build.version");
                if (File.Exists(buildVer))
                {
                    string firstLine = File.ReadLines(buildVer).FirstOrDefault() ?? string.Empty;
                    _gameVersion = firstLine.Trim();
                }
            }
        }
        catch
        {
            // Non-critical metadata
        }
    }

    private void ResetTrackedObjects()
    {
        _invoker.Unhook(writeBack: false);
        _itemTracker.Reset();
        _lastTracerScanUtc = DateTime.MinValue;
        _prevTracerEnabled = false;
        _world = 0;
        _worldSettings = 0;
        _gameState = 0;
        _playerController = 0;
        _pawn = 0;
        _moveComp = 0;
        _backpack = 0;
        _backpackPower = 0;
        _backpackPrinter = 0;
        _deformTool = 0;
        _deformPower = 0;
        _spotLight = 0;
        _isAuthority = true;
        _playerCount = 1;
        _fuelFreeCodePatched = false;
        _origFuelFreeBytes = null;
        _savedFuelRates.Clear();
        _savedPrinterStates.Clear();
        _cachedFuelConsumers.Clear();
        _cachedJetpacks.Clear();
        _cachedWorldPrinters.Clear();
        _cachedFuelItems.Clear();
        _lastGObjectScanUtc = DateTime.MinValue;
    }

    private void ResolveLivePointers()
    {
        ulong prevWorld = _world;
        ulong prevPawn = _pawn;

        _world = _ue.GetGWorld();
        if (!ProcessMemory.IsValidPointer(_world) || _ue.GetObjectClassName(_world) != "World")
        {
            ResetTrackedObjects();
            return;
        }

        if (prevWorld != 0 && prevWorld != _world)
        {
            // Level changed (Main menu <-> Planet save)
            _invoker.Unhook(writeBack: false);
            _savedFuelRates.Clear();
            _savedPrinterStates.Clear();
            _forceRescanGObjects = true;
        }

        _gameState = _ue.ReadObjectProperty(_world, "GameState");
        ulong persistentLevel = _ue.ReadObjectProperty(_world, "PersistentLevel");
        _worldSettings = ProcessMemory.IsValidPointer(persistentLevel)
            ? _ue.ReadObjectProperty(persistentLevel, "WorldSettings")
            : 0;

        ulong gameInstance = _ue.ReadObjectProperty(_world, "OwningGameInstance");
        _playerController = 0;
        if (ProcessMemory.IsValidPointer(gameInstance))
        {
            var (lpData, lpCount) = _ue.ReadTArrayProperty(gameInstance, "LocalPlayers");
            if (ProcessMemory.IsValidPointer(lpData) && lpCount > 0)
            {
                ulong localPlayer = _mem.ReadUInt64(lpData);
                if (ProcessMemory.IsValidPointer(localPlayer))
                    _playerController = _ue.ReadObjectProperty(localPlayer, "PlayerController");
            }
        }

        _pawn = 0;
        if (ProcessMemory.IsValidPointer(_playerController))
        {
            _pawn = _ue.ReadObjectProperty(_playerController, "AcknowledgedPawn");
            if (!ProcessMemory.IsValidPointer(_pawn))
                _pawn = _ue.ReadObjectProperty(_playerController, "Pawn");
        }

        // Verify Pawn is an AstroCharacter / DesignAstro_C (not MainMenu camera pawn)
        bool isAstroPawn = ProcessMemory.IsValidPointer(_pawn) &&
                           _ue.TryGetProperty(_pawn, "AstroMovementComponent", out _);

        if (!isAstroPawn)
        {
            _itemTracker.Reset();
            _prevTracerEnabled = false;
            _pawn = 0;
            _moveComp = 0;
            _backpack = 0;
            _backpackPower = 0;
            _backpackPrinter = 0;
            _deformTool = 0;
            _deformPower = 0;
            _spotLight = 0;
            _isAuthority = true;
            _playerCount = 1;
            return;
        }

        // Detect Single-Player / Local Host (ROLE_Authority == 3) vs Multiplayer Client (< 3)
        byte pawnRole = _ue.ReadByteProperty(_pawn, "Role", 3);
        _isAuthority = pawnRole == 3;
        if (ProcessMemory.IsValidPointer(_gameState))
        {
            var (_, pCount) = _ue.ReadTArrayProperty(_gameState, "PlayerArray");
            _playerCount = Math.Max(1, pCount);
        }
        else
        {
            _playerCount = 1;
        }

        if (prevPawn != 0 && prevPawn != _pawn)
            _forceRescanGObjects = true;

        _moveComp = _ue.ReadObjectProperty(_pawn, "AstroMovementComponent");
        _spotLight = _ue.ReadObjectProperty(_pawn, "SpotLight");

        // Resolve Backpack via ChildActorComponent or ControlledVehicle fallback
        _backpack = 0;
        ulong bpChildComp = _ue.ReadObjectProperty(_pawn, "backpackChildActorComponent");
        if (ProcessMemory.IsValidPointer(bpChildComp))
            _backpack = _ue.ReadObjectProperty(bpChildComp, "ChildActor");
        if (!ProcessMemory.IsValidPointer(_backpack) && ProcessMemory.IsValidPointer(_playerController))
        {
            ulong cv = _ue.ReadObjectProperty(_playerController, "ControlledVehicle");
            if (ProcessMemory.IsValidPointer(cv) && _ue.GetObjectClassName(cv).Contains("Backpack", StringComparison.OrdinalIgnoreCase))
                _backpack = cv;
        }

        if (ProcessMemory.IsValidPointer(_backpack))
        {
            _backpackPower = _ue.ReadObjectProperty(_backpack, "Power Battery");
            _backpackPrinter = _ue.ReadObjectProperty(_backpack, "printer");
            _deformTool = _ue.ReadObjectProperty(_backpack, "Deform Tool");
        }
        else
        {
            _backpackPower = 0;
            _backpackPrinter = 0;
            _deformTool = 0;
        }

        if (!ProcessMemory.IsValidPointer(_deformTool) && ProcessMemory.IsValidPointer(_playerController))
            _deformTool = _ue.ReadObjectProperty(_playerController, "DeformToolEventsAreBoundTo");

        _deformPower = ProcessMemory.IsValidPointer(_deformTool)
            ? _ue.ReadObjectProperty(_deformTool, "PowerComponent")
            : 0;

        // Periodically refresh GObjects caches ONLY when world-wide cheats are active (or forced on toggle)
        bool needWorldScan = State.UnlimitedJetpackFuel || State.FreeAndFastWorldPrinters;
        if (needWorldScan && (_forceRescanGObjects || (DateTime.UtcNow - _lastGObjectScanUtc).TotalSeconds >= 5.0))
        {
            RefreshWorldObjectCaches();
        }

        // Refresh read-only Item Tracer cache (works in both Single-Player and Co-op!)
        if (State.TracerEnabled)
        {
            bool scanDue = !_prevTracerEnabled || (DateTime.UtcNow - _lastTracerScanUtc).TotalMilliseconds >= 350.0;
            _itemTracker.RefreshCache(_world, _playerController, _pawn, _backpack, scanItems: scanDue);
            if (scanDue)
                _lastTracerScanUtc = DateTime.UtcNow;
            _prevTracerEnabled = true;
        }
        else if (_prevTracerEnabled)
        {
            _itemTracker.Reset();
            _prevTracerEnabled = false;
        }
    }

    private void RefreshWorldObjectCaches()
    {
        _lastGObjectScanUtc = DateTime.UtcNow;
        _forceRescanGObjects = false;

        var classesToResolve = new HashSet<string>(StringComparer.Ordinal)
        {
            "FuelConsumerComponent",
            "PrinterComponent",
            "HydrazineJetpack_BP_C",
            "JetpackItem",
            "ItemComponent"
        };

        var found = new Dictionary<string, List<ulong>>(StringComparer.Ordinal)
        {
            ["FuelConsumerComponent"] = new(),
            ["PrinterComponent"] = new(),
            ["HydrazineJetpack_BP_C"] = new(),
            ["ItemComponent"] = new()
        };

        _ue.ScanGObjectsForClassesAndInstances(classesToResolve, found, resolveClassesOnly: true);
        _ue.ScanGObjectsForClassesAndInstances(classesToResolve, found, resolveClassesOnly: false);

        _cachedFuelConsumers = found["FuelConsumerComponent"];
        _cachedJetpacks = found["HydrazineJetpack_BP_C"];
        _cachedWorldPrinters = found["PrinterComponent"];

        // Filter ItemComponents that belong to Hydrazine/Fuel canisters (only items with Capacity > 0 and Amount > 0)
        var fuelItems = new List<ulong>();
        foreach (ulong ic in found["ItemComponent"])
        {
            ulong itemType = _ue.ReadObjectProperty(ic, "ItemType");
            ulong subType = _ue.ReadObjectProperty(ic, "storedSubItemType");
            string tName = ProcessMemory.IsValidPointer(itemType) ? _ue.GetObjectBaseName(itemType) : string.Empty;
            string sName = ProcessMemory.IsValidPointer(subType) ? _ue.GetObjectBaseName(subType) : string.Empty;
            if (tName.Contains("Hydrazine", StringComparison.OrdinalIgnoreCase) ||
                tName.Equals("Fuel_C", StringComparison.OrdinalIgnoreCase) ||
                sName.Contains("Hydrazine", StringComparison.OrdinalIgnoreCase) ||
                sName.Equals("Fuel_C", StringComparison.OrdinalIgnoreCase))
            {
                fuelItems.Add(ic);
            }
        }
        _cachedFuelItems = fuelItems;
    }

    private void ApplyCheatsTick()
    {
        // 1. Pending Byte Additions (Authority / Single-Player only)
        if (ProcessMemory.IsValidPointer(_gameState) && _isAuthority)
        {
            while (_pendingByteAdditions.Count > 0)
            {
                float add = _pendingByteAdditions.Dequeue();
                float cur = _ue.ReadFloatProperty(_gameState, "CurrentResearchPointBalance");
                float next = Math.Max(0f, cur + add);
                _ue.WriteFloatProperty(_gameState, "CurrentResearchPointBalance", next);
            }

            if (State.UnlimitedBytes)
            {
                float cur = _ue.ReadFloatProperty(_gameState, "CurrentResearchPointBalance");
                if (cur < 999999f)
                    _ue.WriteFloatProperty(_gameState, "CurrentResearchPointBalance", 999999f);
            }
        }
        else
        {
            _pendingByteAdditions.Clear();
        }

        // 2. Game Speed (WorldSettings.TimeDilation)
        if (ProcessMemory.IsValidPointer(_worldSettings))
        {
            bool speedActive = Math.Abs(State.GameSpeed - 1.0f) > 0.01f;
            if (speedActive || Math.Abs(_prevGameSpeed - 1.0f) > 0.01f)
            {
                _ue.WriteFloatProperty(_worldSettings, "TimeDilation", Math.Clamp(State.GameSpeed, 0.2f, 5.0f));
                _prevGameSpeed = State.GameSpeed;
            }
        }

        if (!ProcessMemory.IsValidPointer(_pawn))
        {
            DrainPendingSpawnsWithError("Öğe oluşturmak için bir oyun kaydında olmalısınız.");
            return;
        }

        // 2b. Process Pending Item / Resource Spawns (Single-Player / Host authority only)
        ProcessPendingSpawns();

        // 3. Sınırsız Sağlık / Ölümsüzlük (APawn::ShouldTakeDamage checks Role == ROLE_Authority)
        if (State.UnlimitedHealth && _isAuthority)
        {
            _ue.WriteBoolProperty(_pawn, "bInvincible", true);
            _ue.WriteBoolProperty(_pawn, "bIsImmuneToDamage", true);
            _ue.WriteBoolProperty(_pawn, "bCanBeDamaged", false);
            float maxHp = _ue.ReadFloatProperty(_pawn, "MaxHealth", 1.0f);
            if (maxHp <= 0f) maxHp = 1.0f;
            _ue.WriteFloatProperty(_pawn, "Health", maxHp);
            _prevUnlimitedHealth = true;
        }
        else if (_prevUnlimitedHealth)
        {
            _ue.WriteBoolProperty(_pawn, "bInvincible", false);
            _ue.WriteBoolProperty(_pawn, "bIsImmuneToDamage", false);
            _ue.WriteBoolProperty(_pawn, "bCanBeDamaged", true);
            _prevUnlimitedHealth = false;
        }

        // 4. Sınırsız Oksijen & Oksijen Kaybı Çarpanı
        if (State.UnlimitedOxygen)
        {
            _ue.WriteBoolProperty(_pawn, "bFreeOxygen", true);
            _ue.WriteBoolProperty(_pawn, "bIsSuffocating", false);
            _ue.WriteFloatProperty(_pawn, "OxygenLevel", 1.0f);
            _ue.WriteFloatProperty(_pawn, "OxygenUseMultiplier", 0.0f);
            _prevUnlimitedOxygen = true;
        }
        else
        {
            if (_prevUnlimitedOxygen)
            {
                _ue.WriteBoolProperty(_pawn, "bFreeOxygen", false);
                _ue.WriteFloatProperty(_pawn, "OxygenUseMultiplier", Math.Clamp(State.OxygenUseMultiplier, 0.0f, 3.0f));
                _prevUnlimitedOxygen = false;
                _prevOxygenMult = State.OxygenUseMultiplier;
            }
            else if (Math.Abs(State.OxygenUseMultiplier - _prevOxygenMult) > 0.005f || Math.Abs(State.OxygenUseMultiplier - 1.0f) > 0.005f)
            {
                _ue.WriteFloatProperty(_pawn, "OxygenUseMultiplier", Math.Clamp(State.OxygenUseMultiplier, 0.0f, 3.0f));
                _prevOxygenMult = State.OxygenUseMultiplier;
            }
        }

        // 5. Sınırsız Güç (Enerji) — uses verified PowerComponent bFreePower (bit 0x80) & bChargeDirty (next byte bit 0x01)
        if (State.UnlimitedPower)
        {
            _ue.WriteBoolProperty(_pawn, "bIsPowered", true);
            ApplyFreePowerToComponent(_backpackPower, true);
            ApplyFreePowerToComponent(_deformPower, true);
            if (ProcessMemory.IsValidPointer(_deformTool))
            {
                _ue.WriteBoolProperty(_deformTool, "bDeformationFullPower", true);
                _ue.WriteFloatProperty(_deformTool, "LowPowerMultiplier", 1.0f);
            }
            _prevUnlimitedPower = true;
        }
        else if (_prevUnlimitedPower)
        {
            ApplyFreePowerToComponent(_backpackPower, false);
            ApplyFreePowerToComponent(_deformPower, false);
            if (ProcessMemory.IsValidPointer(_deformTool) && !State.FastTerrainTool)
                _ue.WriteFloatProperty(_deformTool, "LowPowerMultiplier", DefaultLowPowerMult);
            _prevUnlimitedPower = false;
        }

        // 6. Düşme Hasarı Yok (CalculateFallDamage -> ApplyDamage -> ShouldTakeDamage requires ROLE_Authority)
        if (ProcessMemory.IsValidPointer(_moveComp))
        {
            if (State.NoFallDamage && _isAuthority)
            {
                // Keep Max strictly > Min so (speed - Min) / (Max - Min) in CalculateFallDamage can never divide by zero
                _ue.WriteFloatProperty(_moveComp, "MinFallingDamageVelocity", 999999f);
                _ue.WriteFloatProperty(_moveComp, "MaxFallingDamageVelocity", 2000000f);
                _prevNoFallDamage = true;
            }
            else if (_prevNoFallDamage)
            {
                _ue.WriteFloatProperty(_moveComp, "MinFallingDamageVelocity", DefaultMinFallVel);
                _ue.WriteFloatProperty(_moveComp, "MaxFallingDamageVelocity", DefaultMaxFallVel);
                _prevNoFallDamage = false;
            }

            // 7. Süper Zıplama
            if (State.SuperJump)
            {
                _ue.WriteFloatProperty(_moveComp, "JumpVerticalImpulse", DefaultJumpImpulse * Math.Clamp(State.JumpMultiplier, 1.0f, 5.0f));
                _prevSuperJump = true;
            }
            else if (_prevSuperJump)
            {
                _ue.WriteFloatProperty(_moveComp, "JumpVerticalImpulse", DefaultJumpImpulse);
                _prevSuperJump = false;
            }

            // 8. Süper Hız
            if (State.SuperSpeed)
            {
                float walkMult = Math.Clamp(State.WalkSpeedMultiplier, 1.0f, 6.0f);
                float sprintMult = Math.Clamp(State.SprintSpeedMultiplier, 1.0f, 5.0f);
                _ue.WriteFloatProperty(_moveComp, "MaxSpeed", DefaultMaxSpeed * walkMult);
                _ue.WriteFloatProperty(_moveComp, "MaxAcceleration", DefaultMaxAcceleration * walkMult);
                _ue.WriteFloatProperty(_moveComp, "SprintMultiplier", DefaultSprintMultiplier * sprintMult);
                _prevSuperSpeed = true;
            }
            else if (_prevSuperSpeed)
            {
                _ue.WriteFloatProperty(_moveComp, "MaxSpeed", DefaultMaxSpeed);
                _ue.WriteFloatProperty(_moveComp, "MaxAcceleration", DefaultMaxAcceleration);
                _ue.WriteFloatProperty(_moveComp, "SprintMultiplier", DefaultSprintMultiplier);
                _prevSuperSpeed = false;
            }

            // 9. Düşük Yerçekimi
            if (State.LowGravity)
            {
                _ue.WriteFloatProperty(_moveComp, "Gravity", DefaultGravity * Math.Clamp(State.GravityMultiplier, 0.05f, 2.0f));
                _prevLowGravity = true;
            }
            else if (_prevLowGravity)
            {
                _ue.WriteFloatProperty(_moveComp, "Gravity", DefaultGravity);
                _prevLowGravity = false;
            }
        }

        // 10. Sınırsız Jetpack / İtici Yakıtı (Single-Player / Host authority)
        if (State.UnlimitedJetpackFuel && _isAuthority)
        {
            // Patch AstroGameState::IsFuelFreeCreative -> mov al, 1; ret (works even with empty/no canister without enabling Creative Mode!)
            SetFuelFreeCodePatch(true);

            if (!_prevUnlimitedFuel && _cachedFuelConsumers.Count == 0)
                RefreshWorldObjectCaches();

            foreach (ulong fc in _cachedFuelConsumers)
            {
                if (!ProcessMemory.IsValidPointer(fc))
                    continue;
                if (!_savedFuelRates.ContainsKey(fc))
                {
                    float rate = _ue.ReadFloatProperty(fc, "ConsumptionRate", 0.0075f);
                    if (rate > 0.00001f && rate < 100f)
                        _savedFuelRates[fc] = rate;
                }
                _ue.WriteFloatProperty(fc, "ConsumptionRate", 0.0f);
            }

            // Clear empty/low fuel state on player-owned jetpacks & keep fuel canisters topped up
            foreach (ulong jet in _cachedJetpacks)
            {
                if (!ProcessMemory.IsValidPointer(jet))
                    continue;
                ulong ownerChar = _ue.ReadObjectProperty(jet, "AstroCharacter");
                if (ownerChar == _pawn)
                {
                    if (_ue.TryGetProperty(jet, "RemainingFuelStateReplicated", out var rfProp))
                    {
                        ulong rfAddr = jet + (ulong)rfProp.Offset;
                        _mem.WriteByte(rfAddr, 0);     // EFuelState::Full (replicated)
                        _mem.WriteByte(rfAddr + 1, 0); // EFuelState::Full (local shadow)
                    }
                    ulong ic = _ue.ReadObjectProperty(jet, "ItemComponent");
                    TopUpItemComponentIfNeeded(ic, forceFull: true);
                }
            }

            foreach (ulong fuelIc in _cachedFuelItems)
            {
                TopUpItemComponentIfNeeded(fuelIc, forceFull: false);
            }

            _prevUnlimitedFuel = true;
        }
        else if (_prevUnlimitedFuel || _fuelFreeCodePatched)
        {
            SetFuelFreeCodePatch(false);
            foreach (var (fc, origRate) in _savedFuelRates)
            {
                if (ProcessMemory.IsValidPointer(fc))
                    _ue.WriteFloatProperty(fc, "ConsumptionRate", origRate);
            }
            _savedFuelRates.Clear();
            _prevUnlimitedFuel = false;
        }

        // 11. Hızlı Kazı / Arazi Aracı
        if (ProcessMemory.IsValidPointer(_deformTool))
        {
            if (State.FastTerrainTool)
            {
                _ue.WriteFloatProperty(_deformTool, "BaseDeformationItensity", DefaultDigIntensity * Math.Clamp(State.DigSpeedMultiplier, 1.0f, 10.0f));
                _ue.WriteFloatProperty(_deformTool, "BaseBrushDeformationScale", DefaultBrushScale * Math.Clamp(State.BrushSizeMultiplier, 0.5f, 3.0f));
                _ue.WriteFloatProperty(_deformTool, "ToolRange", DefaultToolRange * Math.Clamp(State.ToolRangeMultiplier, 1.0f, 2.5f));
                _ue.WriteBoolProperty(_deformTool, "bDeformationFullPower", true);
                _ue.WriteFloatProperty(_deformTool, "LowPowerMultiplier", 1.0f);
                _prevFastTerrain = true;
            }
            else if (_prevFastTerrain)
            {
                _ue.WriteFloatProperty(_deformTool, "BaseDeformationItensity", DefaultDigIntensity);
                _ue.WriteFloatProperty(_deformTool, "BaseBrushDeformationScale", DefaultBrushScale);
                _ue.WriteFloatProperty(_deformTool, "ToolRange", DefaultToolRange);
                if (!State.UnlimitedPower)
                    _ue.WriteFloatProperty(_deformTool, "LowPowerMultiplier", DefaultLowPowerMult);
                _prevFastTerrain = false;
            }

            if (State.IgnoreTerrainHardness)
            {
                // All 3 survival hardness checks (GetEffectiveHardnessTier 0x01C89A26, Deform 0x01C90DE3,
                // UpdateBrushIndicator 0x01CA8B17) read DeformTool.RepAugmentState.AugmentedHardnessTier (+0x880).
                // Creative Mode uses 10.0f (0x04B754A4) to bypass all terrain hardness tiers without needing a Drill Mod.
                if (_ue.TryGetStructFieldOffset(_deformTool, "RepAugmentState", "AugmentedHardnessTier", out int hardnessOff))
                {
                    ulong addr = _deformTool + (ulong)hardnessOff;
                    if (!_prevIgnoreHardness)
                    {
                        float cur = _mem.ReadFloat(addr);
                        _savedHardnessTier = cur is >= 0f and < 9.5f ? cur : 0f;
                    }
                    _mem.WriteFloat(addr, 10.0f);
                }
                _ue.WriteBoolProperty(_deformTool, "bCreativeModeIgnoreHardness", true);
                _ue.WriteFloatProperty(_deformTool, "DeformTier", 3.0f);
                _prevIgnoreHardness = true;
            }
            else if (_prevIgnoreHardness)
            {
                if (_ue.TryGetStructFieldOffset(_deformTool, "RepAugmentState", "AugmentedHardnessTier", out int hardnessOff))
                {
                    _mem.WriteFloat(_deformTool + (ulong)hardnessOff, _savedHardnessTier);
                }
                _ue.WriteBoolProperty(_deformTool, "bCreativeModeIgnoreHardness", false);
                _ue.WriteFloatProperty(_deformTool, "DeformTier", 0.0f);
                _prevIgnoreHardness = false;
            }
        }

        // 12. Işık Yoğunluğu
        bool lightChanged = Math.Abs(State.LightIntensityMultiplier - 1.0f) > 0.01f;
        if (lightChanged || Math.Abs(_prevLightMult - 1.0f) > 0.01f)
        {
            float mult = Math.Clamp(State.LightIntensityMultiplier, 0.25f, 10.0f);
            _ue.WriteFloatProperty(_pawn, "LightIntensity", DefaultLightIntensity * mult);
            if (ProcessMemory.IsValidPointer(_spotLight))
            {
                _ue.WriteFloatProperty(_spotLight, "Intensity", DefaultLightIntensity * mult);
                _ue.WriteFloatProperty(_spotLight, "AttenuationRadius", DefaultSpotAttenuation * Math.Min(mult, 4.0f));
            }
            _prevLightMult = State.LightIntensityMultiplier;
        }

        // 13. Sırt Çantası Yazıcısı (Hızlı & Bedava — Single-Player / Host authority)
        if (ProcessMemory.IsValidPointer(_backpackPrinter) && _isAuthority)
        {
            if (State.FastBackpackCraft)
            {
                _ue.WriteFloatProperty(_backpackPrinter, "PrintSpeed", 5.0f);
                _prevFastBackpackCraft = true;
            }
            else if (_prevFastBackpackCraft)
            {
                _ue.WriteFloatProperty(_backpackPrinter, "PrintSpeed", DefaultBackpackPrintSpeed);
                _prevFastBackpackCraft = false;
            }

            if (State.FreeBackpackCraft)
            {
                _ue.WriteBoolProperty(_backpackPrinter, "RequireResources", false);
                _ue.WriteBoolProperty(_backpackPrinter, "RequiresPower", false);
                _prevFreeBackpackCraft = true;
            }
            else if (_prevFreeBackpackCraft)
            {
                _ue.WriteBoolProperty(_backpackPrinter, "RequireResources", true);
                _ue.WriteBoolProperty(_backpackPrinter, "RequiresPower", true);
                _prevFreeBackpackCraft = false;
            }
        }

        // 14. Ücretsiz & Hızlı Tüm Dünya Yazıcıları (Single-Player / Host authority)
        if (State.FreeAndFastWorldPrinters && _isAuthority)
        {
            if (!_prevFreeWorldPrinters && _cachedWorldPrinters.Count == 0)
                RefreshWorldObjectCaches();

            foreach (ulong pr in _cachedWorldPrinters)
            {
                if (!ProcessMemory.IsValidPointer(pr) || pr == _backpackPrinter)
                    continue;
                if (!_savedPrinterStates.ContainsKey(pr))
                {
                    bool reqRes = _ue.ReadBoolProperty(pr, "RequireResources", true);
                    bool reqPow = _ue.ReadBoolProperty(pr, "RequiresPower", true);
                    float spd = _ue.ReadFloatProperty(pr, "PrintSpeed", 1.0f);
                    _savedPrinterStates[pr] = (reqRes, reqPow, spd);
                }
                _ue.WriteBoolProperty(pr, "RequireResources", false);
                _ue.WriteBoolProperty(pr, "RequiresPower", false);
                _ue.WriteFloatProperty(pr, "PrintSpeed", 5.0f);
            }
            _prevFreeWorldPrinters = true;
        }
        else if (_prevFreeWorldPrinters)
        {
            foreach (var (pr, orig) in _savedPrinterStates)
            {
                if (!ProcessMemory.IsValidPointer(pr))
                    continue;
                _ue.WriteBoolProperty(pr, "RequireResources", orig.reqRes);
                _ue.WriteBoolProperty(pr, "RequiresPower", orig.reqPow);
                _ue.WriteFloatProperty(pr, "PrintSpeed", orig.speed);
            }
            _savedPrinterStates.Clear();
            _prevFreeWorldPrinters = false;
        }
    }

    private void DrainPendingSpawnsWithError(string error)
    {
        while (_pendingSpawns.Count > 0)
        {
            _pendingSpawns.Dequeue();
            SpawnCompleted?.Invoke(false, error);
        }
    }

    private void ProcessPendingSpawns()
    {
        if (_pendingSpawns.Count == 0)
            return;

        if (!_isAuthority)
        {
            DrainPendingSpawnsWithError("Öğe/Kaynak oluşturma yalnızca Tek Oyunculu (veya kendi host ettiğiniz) kayıtta çalışır.");
            return;
        }

        while (_pendingSpawns.Count > 0)
        {
            var req = _pendingSpawns.Dequeue();
            ulong itemTypeClass = _ue.ResolveClassByName(req.ItemTypeClass);
            if (!ProcessMemory.IsValidPointer(itemTypeClass))
            {
                SpawnCompleted?.Invoke(false, $"{req.DisplayName} sınıfı bellekte bulunamadı ({req.ItemTypeClass}).");
                continue;
            }

            ulong cdo = _ue.GetClassDefaultObject(itemTypeClass);
            ulong pickupClass = ProcessMemory.IsValidPointer(cdo)
                ? _ue.ReadObjectProperty(cdo, "PickupActor")
                : 0;
            if (!ProcessMemory.IsValidPointer(pickupClass))
                pickupClass = itemTypeClass;

            bool ok = _invoker.SpawnItem(
                _playerController,
                _pawn,
                pickupClass,
                itemTypeClass,
                req.Packaged,
                req.Count,
                out string msg);

            SpawnCompleted?.Invoke(ok, ok ? $"{req.DisplayName}: {msg}" : $"{req.DisplayName} oluşturulamadı: {msg}");
        }
    }

    private void SetFuelFreeCodePatch(bool enable)
    {
        ulong addr = _ue.IsFuelFreeCreativeAddr;
        if (!ProcessMemory.IsValidPointer(addr))
            return;

        if (enable)
        {
            if (_fuelFreeCodePatched)
                return;

            byte[]? cur = _mem.ReadBytes(addr, 3);
            if (cur is null)
                return;

            // Only save original bytes if not already patched
            if (!(cur[0] == 0xB0 && cur[1] == 0x01 && cur[2] == 0xC3))
                _origFuelFreeBytes = cur;

            if (_mem.WriteProtectedBytes(addr, [0xB0, 0x01, 0xC3])) // mov al, 1; ret
                _fuelFreeCodePatched = true;
        }
        else if (_fuelFreeCodePatched)
        {
            byte[] restore = _origFuelFreeBytes ?? [0xF6, 0x81, 0xC2];
            _mem.WriteProtectedBytes(addr, restore);
            _fuelFreeCodePatched = false;
        }
    }

    private void ApplyFreePowerToComponent(ulong powerComp, bool enable)
    {
        if (!ProcessMemory.IsValidPointer(powerComp))
            return;

        // Verified via PowerComponent::HandleFreePowerChanged & SetCurrentCharge:
        // Enabled property byte (+0xE8) bit 0x80 = bFreePower
        // Next byte (+0xE9) bit 0x01 = bChargeDirty (syncs CurrentCharge into StreamingPowerSystem)
        if (_ue.TryGetProperty(powerComp, "Enabled", out var enabledProp))
        {
            ulong flagsAddr = powerComp + (ulong)enabledProp.Offset + enabledProp.BoolByteOffset;
            _mem.WriteBoolBit(flagsAddr, 0x80, enable);

            if (enable)
            {
                float cap = _ue.ReadFloatProperty(powerComp, "StorageCapacity", 0f);
                if (cap > 0f)
                {
                    _ue.WriteFloatProperty(powerComp, "CurrentCharge", cap);
                    _mem.WriteBoolBit(flagsAddr + 1, 0x01, true);
                }
                _ue.WriteFloatProperty(powerComp, "CurrentAvailablePower", 1000.0f);
            }
        }
    }

    private void TopUpItemComponentIfNeeded(ulong itemComp, bool forceFull)
    {
        if (!ProcessMemory.IsValidPointer(itemComp))
            return;

        float cap = _ue.ReadFloatProperty(itemComp, "Capacity", 0f);
        if (cap <= 0f || cap > 256f)
            return;

        int maxAmount = (int)Math.Round(cap * FullResourceUnitAmount);
        int curAmount = _ue.ReadIntProperty(itemComp, "Amount", 0);
        if ((forceFull && curAmount < maxAmount) || (!forceFull && curAmount > 0 && curAmount < maxAmount))
        {
            _ue.WriteIntProperty(itemComp, "Amount", maxAmount);
        }
    }

    private TrainerTelemetry BuildTelemetry()
    {
        bool inWorld = ProcessMemory.IsValidPointer(_pawn);
        string worldName = ProcessMemory.IsValidPointer(_world) ? _ue.GetObjectName(_world) : string.Empty;
        float bytes = ProcessMemory.IsValidPointer(_gameState)
            ? _ue.ReadFloatProperty(_gameState, "CurrentResearchPointBalance")
            : 0f;

        float oxyPct = 0f;
        float hpPct = 0f;
        if (inWorld)
        {
            oxyPct = Math.Clamp(_ue.ReadFloatProperty(_pawn, "OxygenLevel", 0f) * 100f, 0f, 100f);
            float hp = _ue.ReadFloatProperty(_pawn, "Health", 1f);
            float maxHp = Math.Max(0.01f, _ue.ReadFloatProperty(_pawn, "MaxHealth", 1f));
            hpPct = Math.Clamp((hp / maxHp) * 100f, 0f, 100f);
        }

        float batPct = 0f;
        if (ProcessMemory.IsValidPointer(_backpackPower))
        {
            float charge = _ue.ReadFloatProperty(_backpackPower, "CurrentCharge", 0f);
            float cap = Math.Max(0.01f, _ue.ReadFloatProperty(_backpackPower, "StorageCapacity", 10f));
            batPct = Math.Clamp((charge / cap) * 100f, 0f, 100f);
        }

        string status = inWorld
            ? _isAuthority
                ? $"Tek Oyunculu / Host • PID {_mem.ProcessId} • {_ue.ResolveMethod}"
                : $"Çok Oyunculu İstemci ({_playerCount} oyuncu) • PID {_mem.ProcessId}"
            : $"Ana menüde / Yükleniyor • PID {_mem.ProcessId}";

        return new TrainerTelemetry
        {
            IsAttached = true,
            IsInWorld = inWorld,
            IsAuthority = _isAuthority,
            PlayerCount = _playerCount,
            ProcessId = _mem.ProcessId,
            WorldName = worldName,
            GameVersion = string.IsNullOrEmpty(_gameVersion) ? "Steam Shipping" : _gameVersion,
            ResolveMethod = _ue.ResolveMethod,
            BytesBalance = bytes,
            OxygenPercent = oxyPct,
            BatteryPercent = batPct,
            HealthPercent = hpPct,
            HasJetpack = _cachedJetpacks.Count > 0,
            WorldPrintersFound = _cachedWorldPrinters.Count,
            StatusMessage = status,
            GameInstallDir = _gameInstallDir
        };
    }

    private void EmitTelemetry(TrainerTelemetry t)
    {
        try
        {
            TelemetryUpdated?.Invoke(t);
        }
        catch
        {
            // Ignore UI listener exceptions during shutdown
        }
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            _workerTask?.Wait(800);
        }
        catch
        {
            // Ignore shutdown races
        }

        try
        {
            DisableAllCheatsAndRestore();
            _invoker.Unhook(writeBack: true);
        }
        catch
        {
            // Best-effort cleanup on exit
        }

        _cts?.Dispose();
        _mem.Dispose();
    }
}
