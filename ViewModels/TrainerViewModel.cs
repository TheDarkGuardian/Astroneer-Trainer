using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AstroneerTrainer.Engine;
using AstroneerTrainer.Overlay;
using AstroneerTrainer.Services;

namespace AstroneerTrainer.ViewModels;

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed class TrainerViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly AstroneerCheatEngine _engine;
    private readonly GlobalHotkeyService _hotkeys;
    private readonly TrainerSettings _settings;
    private TracerOverlayWindow? _overlay;

    private bool _isAttached;
    private bool _isInWorld;
    private bool _isAuthority = true;
    private bool _isMultiplayerClient;
    private string _clientWarningText = string.Empty;
    private string _statusMessage = "Astroneer bekleniyor (Steam)...";
    private string _connectionLabel = "OYUN BEKLENİYOR";
    private string _gameVersion = "Steam • UE4";
    private string _worldSummary = "Oyun başlatıldığında otomatik bağlanır";
    private string _bytesDisplay = "0";
    private string _oxygenDisplay = "—";
    private string _batteryDisplay = "—";
    private ImageSource? _heroBannerImage;
    private bool _heroLoaded;

    private string? _rebindingCheatId;
    private string _activityToast = "Kısayol tuşları oyun içindeyken de çalışır.";

    // Category expansion states
    private bool _isTracerExpanded = true;
    private bool _isPlayerExpanded = true;
    private bool _isInventoryExpanded = true;
    private bool _isTerrainExpanded = true;
    private bool _isGameExpanded = true;
    private bool _isPhysicsExpanded = true;

    // Envanter (Spawn Item / Give Resource)
    private SpawnCatalogEntry _selectedResource = CatalogData.Resources[0];
    private int _resourceCount = 1;
    private SpawnCatalogEntry _selectedItem = CatalogData.Items[0];
    private int _itemCount = 1;
    private bool _spawnPackaged;

    // UI Settings
    private bool _alwaysOnTop;
    private bool _soundEnabled = true;

    // Byte adder
    private int _bytesToAdd = 5000;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ICommand LaunchGameCommand { get; }
    public ICommand ReconnectCommand { get; }
    public ICommand DisableAllCommand { get; }
    public ICommand ApplyBytesCommand { get; }
    public ICommand IncrementBytesCommand { get; }
    public ICommand DecrementBytesCommand { get; }
    public ICommand BeginRebindCommand { get; }
    public ICommand ResetGameSpeedCommand { get; }
    public ICommand ResetLightCommand { get; }
    public ICommand GiveResourceCommand { get; }
    public ICommand IncrementResourceCountCommand { get; }
    public ICommand DecrementResourceCountCommand { get; }
    public ICommand SpawnItemCommand { get; }
    public ICommand IncrementItemCountCommand { get; }
    public ICommand DecrementItemCountCommand { get; }
    public ICommand SpawnTetherCommand { get; }
    public ICommand QuickSpawnCommand { get; }
    public ICommand PinCurrentLocationCommand { get; }
    public ICommand ClearWaypointsCommand { get; }

    public TrainerViewModel()
    {
        _settings = SettingsService.Load();
        _engine = new AstroneerCheatEngine();
        _hotkeys = new GlobalHotkeyService();

        ApplyLoadedSettings();
        InitializeDefaultHotkeys();

        LaunchGameCommand = new RelayCommand(_ => LaunchAstroneerSteam());
        ReconnectCommand = new RelayCommand(_ =>
        {
            _engine.ForceReconnect();
            ActivityToast = "Oyun bağlantısı yenileniyor...";
        });
        DisableAllCommand = new RelayCommand(_ => DisableAll());
        ApplyBytesCommand = new RelayCommand(_ =>
        {
            if (!IsAttached)
            {
                ActivityToast = "Bayt eklemek için önce Astroneer'a bağlanın.";
                return;
            }
            if (IsInWorld && !IsAuthority)
            {
                ActivityToast = "Bayt ekleme yalnızca Tek Oyunculu / Host oturumunda çalışır.";
                return;
            }
            _engine.QueueAddBytes(BytesToAdd);
            if (SoundEnabled) GlobalHotkeyService.PlayToggleSound(true);
            ActivityToast = $"+{BytesToAdd:N0} Bayt eklendi!";
        });
        IncrementBytesCommand = new RelayCommand(_ => BytesToAdd = Math.Min(1000000, BytesToAdd + (BytesToAdd >= 10000 ? 5000 : 1000)));
        DecrementBytesCommand = new RelayCommand(_ => BytesToAdd = Math.Max(500, BytesToAdd - (BytesToAdd > 10000 ? 5000 : 1000)));
        BeginRebindCommand = new RelayCommand(p => BeginRebind(p as string));
        ResetGameSpeedCommand = new RelayCommand(_ => GameSpeed = 1.0f);
        ResetLightCommand = new RelayCommand(_ => LightIntensityMultiplier = 1.0f);

        GiveResourceCommand = new RelayCommand(_ => TriggerSpawn(SelectedResource.DisplayName, SelectedResource.ItemTypeClass, ResourceCount, packaged: false));
        IncrementResourceCountCommand = new RelayCommand(_ => ResourceCount = Math.Min(8, ResourceCount + 1));
        DecrementResourceCountCommand = new RelayCommand(_ => ResourceCount = Math.Max(1, ResourceCount - 1));

        SpawnItemCommand = new RelayCommand(_ => TriggerSpawn(SelectedItem.DisplayName, SelectedItem.ItemTypeClass, ItemCount, packaged: SpawnPackaged));
        IncrementItemCountCommand = new RelayCommand(_ => ItemCount = Math.Min(5, ItemCount + 1));
        DecrementItemCountCommand = new RelayCommand(_ => ItemCount = Math.Max(1, ItemCount - 1));

        SpawnTetherCommand = new RelayCommand(_ => TriggerSpawn("Bağ Demeti (Tether)", "TetherBundle_C", 1, packaged: false));
        QuickSpawnCommand = new RelayCommand(p =>
        {
            if (p is not string key) return;
            var entry = CatalogData.Resources.Concat(CatalogData.Items).FirstOrDefault(e => e.ItemTypeClass == key);
            if (entry is not null)
                TriggerSpawn(entry.DisplayName, entry.ItemTypeClass, 1, packaged: false);
        });
        PinCurrentLocationCommand = new RelayCommand(_ => PinCurrentLocation());
        ClearWaypointsCommand = new RelayCommand(_ => ClearWaypoints());

        _engine.TelemetryUpdated += OnTelemetryUpdated;
        _engine.SpawnCompleted += OnSpawnCompleted;
        _hotkeys.HotkeyTriggered += OnHotkeyTriggered;

        TryLoadSplashFromCommonSteamPaths();

        _engine.Start();
        _hotkeys.Start();
    }

    private void ApplyLoadedSettings()
    {
        _alwaysOnTop = _settings.AlwaysOnTop;
        _soundEnabled = _settings.SoundEnabled;
        _bytesToAdd = Math.Clamp(_settings.BytesToAdd, 100, 1000000);

        _engine.State.OxygenUseMultiplier = Math.Clamp(_settings.OxygenUseMultiplier, 0.0f, 2.0f);
        _engine.State.DigSpeedMultiplier = Math.Clamp(_settings.DigSpeedMultiplier, 1.0f, 10.0f);
        _engine.State.BrushSizeMultiplier = Math.Clamp(_settings.BrushSizeMultiplier, 0.5f, 3.0f);
        _engine.State.ToolRangeMultiplier = Math.Clamp(_settings.ToolRangeMultiplier, 1.0f, 2.5f);
        _engine.State.GameSpeed = 1.0f; // Always start at 1.0x safety
        _engine.State.LightIntensityMultiplier = 1.0f;
        _engine.State.JumpMultiplier = Math.Clamp(_settings.JumpMultiplier, 1.0f, 4.0f);
        _engine.State.WalkSpeedMultiplier = Math.Clamp(_settings.WalkSpeedMultiplier, 1.0f, 5.0f);
        _engine.State.SprintSpeedMultiplier = Math.Clamp(_settings.SprintSpeedMultiplier, 1.0f, 4.0f);
        _engine.State.GravityMultiplier = Math.Clamp(_settings.GravityMultiplier, 0.1f, 2.0f);
        _engine.State.TracerShowLines = _settings.TracerShowLines;
        _engine.State.TracerShowResources = _settings.TracerShowResources;
        _engine.State.TracerShowPlatformsAndRuby = _settings.TracerShowPlatformsAndRuby;
        _engine.State.TracerMaxDistance = Math.Clamp(_settings.TracerMaxDistance, 25.0f, 500.0f);
        _settings.PinnedWaypoints ??= new List<PinnedWaypoint>();
        _engine.SetPinnedWaypoints(_settings.PinnedWaypoints);
    }

    private void InitializeDefaultHotkeys()
    {
        var defaults = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["UnlimitedHealth"] = 0x70,          // F1
            ["UnlimitedOxygen"] = 0x71,          // F2
            ["UnlimitedPower"] = 0x72,           // F3
            ["NoFallDamage"] = 0x73,             // F4
            ["UnlimitedJetpackFuel"] = 0x74,     // F5
            ["UnlimitedBytes"] = 0x75,           // F6
            ["FastTerrainTool"] = 0x76,          // F7
            ["IgnoreTerrainHardness"] = 0x77,    // F8
            ["FastBackpackCraft"] = 0x78,        // F9
            ["FreeBackpackCraft"] = 0x79,        // F10
            ["FreeAndFastWorldPrinters"] = 0x7A, // F11
            ["SuperJump"] = 0x61,                // Num 1
            ["SuperSpeed"] = 0x62,               // Num 2
            ["LowGravity"] = 0x63,               // Num 3
            ["TracerEnabled"] = 0x64,            // Num 4 (avoids Steam F12 screenshot)
        };

        foreach (var (id, defVk) in defaults)
        {
            int vk = _settings.Hotkeys.TryGetValue(id, out int saved) ? saved : defVk;
            _hotkeys.SetBinding(id, vk);
        }
    }

    private void PersistSettings()
    {
        _settings.AlwaysOnTop = AlwaysOnTop;
        _settings.SoundEnabled = SoundEnabled;
        _settings.BytesToAdd = BytesToAdd;
        _settings.OxygenUseMultiplier = OxygenUseMultiplier;
        _settings.DigSpeedMultiplier = DigSpeedMultiplier;
        _settings.BrushSizeMultiplier = BrushSizeMultiplier;
        _settings.ToolRangeMultiplier = ToolRangeMultiplier;
        _settings.JumpMultiplier = JumpMultiplier;
        _settings.WalkSpeedMultiplier = WalkSpeedMultiplier;
        _settings.SprintSpeedMultiplier = SprintSpeedMultiplier;
        _settings.GravityMultiplier = GravityMultiplier;
        _settings.TracerShowLines = TracerShowLines;
        _settings.TracerShowResources = TracerShowResources;
        _settings.TracerShowPlatformsAndRuby = TracerShowPlatformsAndRuby;
        _settings.TracerMaxDistance = TracerMaxDistance;
        _settings.Hotkeys = _hotkeys.SnapshotBindings();
        SettingsService.Save(_settings);
    }

    // --- Connection & Telemetry Properties ---
    public bool IsAttached { get => _isAttached; private set => SetField(ref _isAttached, value); }
    public bool IsInWorld { get => _isInWorld; private set => SetField(ref _isInWorld, value); }
    public bool IsAuthority { get => _isAuthority; private set => SetField(ref _isAuthority, value); }
    public bool IsMultiplayerClient { get => _isMultiplayerClient; private set => SetField(ref _isMultiplayerClient, value); }
    public string ClientWarningText { get => _clientWarningText; private set => SetField(ref _clientWarningText, value); }
    public string StatusMessage { get => _statusMessage; private set => SetField(ref _statusMessage, value); }
    public string ConnectionLabel { get => _connectionLabel; private set => SetField(ref _connectionLabel, value); }
    public string GameVersion { get => _gameVersion; private set => SetField(ref _gameVersion, value); }
    public string WorldSummary { get => _worldSummary; private set => SetField(ref _worldSummary, value); }
    public string BytesDisplay { get => _bytesDisplay; private set => SetField(ref _bytesDisplay, value); }
    public string OxygenDisplay { get => _oxygenDisplay; private set => SetField(ref _oxygenDisplay, value); }
    public string BatteryDisplay { get => _batteryDisplay; private set => SetField(ref _batteryDisplay, value); }
    public ImageSource? HeroBannerImage { get => _heroBannerImage; private set => SetField(ref _heroBannerImage, value); }
    public string ActivityToast { get => _activityToast; private set => SetField(ref _activityToast, value); }

    public bool IsTracerExpanded { get => _isTracerExpanded; set => SetField(ref _isTracerExpanded, value); }
    public bool IsPlayerExpanded { get => _isPlayerExpanded; set => SetField(ref _isPlayerExpanded, value); }
    public bool IsInventoryExpanded { get => _isInventoryExpanded; set => SetField(ref _isInventoryExpanded, value); }
    public bool IsTerrainExpanded { get => _isTerrainExpanded; set => SetField(ref _isTerrainExpanded, value); }
    public bool IsGameExpanded { get => _isGameExpanded; set => SetField(ref _isGameExpanded, value); }
    public bool IsPhysicsExpanded { get => _isPhysicsExpanded; set => SetField(ref _isPhysicsExpanded, value); }

    public IReadOnlyList<SpawnCatalogEntry> ResourceCatalog => CatalogData.Resources;
    public IReadOnlyList<SpawnCatalogEntry> ItemCatalog => CatalogData.Items;
    public SpawnCatalogEntry SelectedResource { get => _selectedResource; set => SetField(ref _selectedResource, value); }
    public int ResourceCount { get => _resourceCount; set => SetField(ref _resourceCount, Math.Clamp(value, 1, 8)); }
    public SpawnCatalogEntry SelectedItem { get => _selectedItem; set => SetField(ref _selectedItem, value); }
    public int ItemCount { get => _itemCount; set => SetField(ref _itemCount, Math.Clamp(value, 1, 5)); }
    public bool SpawnPackaged { get => _spawnPackaged; set => SetField(ref _spawnPackaged, value); }

    public bool AlwaysOnTop
    {
        get => _alwaysOnTop;
        set { if (SetField(ref _alwaysOnTop, value)) PersistSettings(); }
    }

    public bool SoundEnabled
    {
        get => _soundEnabled;
        set { if (SetField(ref _soundEnabled, value)) PersistSettings(); }
    }

    public int BytesToAdd
    {
        get => _bytesToAdd;
        set { if (SetField(ref _bytesToAdd, Math.Clamp(value, 100, 1000000))) PersistSettings(); }
    }

    public int ActiveCheatCount =>
        (UnlimitedHealth ? 1 : 0) +
        (UnlimitedOxygen ? 1 : 0) +
        (UnlimitedPower ? 1 : 0) +
        (NoFallDamage ? 1 : 0) +
        (UnlimitedJetpackFuel ? 1 : 0) +
        (UnlimitedBytes ? 1 : 0) +
        (FastTerrainTool ? 1 : 0) +
        (IgnoreTerrainHardness ? 1 : 0) +
        (FastBackpackCraft ? 1 : 0) +
        (FreeBackpackCraft ? 1 : 0) +
        (FreeAndFastWorldPrinters ? 1 : 0) +
        (SuperJump ? 1 : 0) +
        (SuperSpeed ? 1 : 0) +
        (LowGravity ? 1 : 0) +
        (TracerEnabled ? 1 : 0);

    public string ActiveCheatBadge => ActiveCheatCount > 0 ? $"{ActiveCheatCount} Aktif" : "Tümü Kapalı";

    // --- Oyuncu Cheats ---
    public bool UnlimitedHealth
    {
        get => _engine.State.UnlimitedHealth;
        set
        {
            if (_engine.State.UnlimitedHealth == value) return;
            _engine.State.UnlimitedHealth = value;
            NotifyCheatChanged(nameof(UnlimitedHealth), "Sınırsız Sağlık", value);
        }
    }

    public bool UnlimitedOxygen
    {
        get => _engine.State.UnlimitedOxygen;
        set
        {
            if (_engine.State.UnlimitedOxygen == value) return;
            _engine.State.UnlimitedOxygen = value;
            NotifyCheatChanged(nameof(UnlimitedOxygen), "Sınırsız Oksijen", value);
        }
    }

    public float OxygenUseMultiplier
    {
        get => _engine.State.OxygenUseMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 0.0f, 2.0f), 1);
            if (Math.Abs(_engine.State.OxygenUseMultiplier - clamped) < 0.001f) return;
            _engine.State.OxygenUseMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(OxygenUseMultiplierText));
            PersistSettings();
        }
    }
    public string OxygenUseMultiplierText => $"{OxygenUseMultiplier:0.0}x";

    public bool UnlimitedPower
    {
        get => _engine.State.UnlimitedPower;
        set
        {
            if (_engine.State.UnlimitedPower == value) return;
            _engine.State.UnlimitedPower = value;
            NotifyCheatChanged(nameof(UnlimitedPower), "Sınırsız Güç", value);
        }
    }

    public bool NoFallDamage
    {
        get => _engine.State.NoFallDamage;
        set
        {
            if (_engine.State.NoFallDamage == value) return;
            _engine.State.NoFallDamage = value;
            NotifyCheatChanged(nameof(NoFallDamage), "Düşme Hasarı Yok", value);
        }
    }

    public bool UnlimitedJetpackFuel
    {
        get => _engine.State.UnlimitedJetpackFuel;
        set
        {
            if (_engine.State.UnlimitedJetpackFuel == value) return;
            _engine.State.UnlimitedJetpackFuel = value;
            if (value) _engine.RequestImmediateGObjectRescan();
            NotifyCheatChanged(nameof(UnlimitedJetpackFuel), "Sınırsız Jetpack / İtici Yakıtı", value);
        }
    }

    public bool UnlimitedBytes
    {
        get => _engine.State.UnlimitedBytes;
        set
        {
            if (_engine.State.UnlimitedBytes == value) return;
            _engine.State.UnlimitedBytes = value;
            NotifyCheatChanged(nameof(UnlimitedBytes), "Sınırsız Baytlar", value);
        }
    }

    // --- Arazi Aracı Cheats ---
    public bool FastTerrainTool
    {
        get => _engine.State.FastTerrainTool;
        set
        {
            if (_engine.State.FastTerrainTool == value) return;
            _engine.State.FastTerrainTool = value;
            NotifyCheatChanged(nameof(FastTerrainTool), "Hızlı Kazı & Süper Arazi Aracı", value);
        }
    }

    public float DigSpeedMultiplier
    {
        get => _engine.State.DigSpeedMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 1.0f, 10.0f), 1);
            if (Math.Abs(_engine.State.DigSpeedMultiplier - clamped) < 0.001f) return;
            _engine.State.DigSpeedMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DigSpeedText));
            PersistSettings();
        }
    }
    public string DigSpeedText => $"{DigSpeedMultiplier:0.0}x";

    public float BrushSizeMultiplier
    {
        get => _engine.State.BrushSizeMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 0.5f, 3.0f), 2);
            if (Math.Abs(_engine.State.BrushSizeMultiplier - clamped) < 0.001f) return;
            _engine.State.BrushSizeMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(BrushSizeText));
            PersistSettings();
        }
    }
    public string BrushSizeText => $"{BrushSizeMultiplier:0.00}x";

    public float ToolRangeMultiplier
    {
        get => _engine.State.ToolRangeMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 1.0f, 2.5f), 2);
            if (Math.Abs(_engine.State.ToolRangeMultiplier - clamped) < 0.001f) return;
            _engine.State.ToolRangeMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ToolRangeText));
            PersistSettings();
        }
    }
    public string ToolRangeText => $"{ToolRangeMultiplier:0.00}x";

    public bool IgnoreTerrainHardness
    {
        get => _engine.State.IgnoreTerrainHardness;
        set
        {
            if (_engine.State.IgnoreTerrainHardness == value) return;
            _engine.State.IgnoreTerrainHardness = value;
            NotifyCheatChanged(nameof(IgnoreTerrainHardness), "Her Zemini Kaz (Sertlik Yoksay)", value);
        }
    }

    // --- Oyun & Üretim Cheats ---
    public float GameSpeed
    {
        get => _engine.State.GameSpeed;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 0.5f, 5.0f), 1);
            if (Math.Abs(_engine.State.GameSpeed - clamped) < 0.001f) return;
            _engine.State.GameSpeed = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GameSpeedText));
        }
    }
    public string GameSpeedText => $"{GameSpeed:0.0}x";

    public float LightIntensityMultiplier
    {
        get => _engine.State.LightIntensityMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 0.5f, 10.0f), 1);
            if (Math.Abs(_engine.State.LightIntensityMultiplier - clamped) < 0.001f) return;
            _engine.State.LightIntensityMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(LightIntensityText));
        }
    }
    public string LightIntensityText => $"{LightIntensityMultiplier:0.0}x";

    public bool FastBackpackCraft
    {
        get => _engine.State.FastBackpackCraft;
        set
        {
            if (_engine.State.FastBackpackCraft == value) return;
            _engine.State.FastBackpackCraft = value;
            NotifyCheatChanged(nameof(FastBackpackCraft), "Hızlı Sırt Çantası Üretimi", value);
        }
    }

    public bool FreeBackpackCraft
    {
        get => _engine.State.FreeBackpackCraft;
        set
        {
            if (_engine.State.FreeBackpackCraft == value) return;
            _engine.State.FreeBackpackCraft = value;
            NotifyCheatChanged(nameof(FreeBackpackCraft), "Bedava Sırt Çantası Üretimi", value);
        }
    }

    public bool FreeAndFastWorldPrinters
    {
        get => _engine.State.FreeAndFastWorldPrinters;
        set
        {
            if (_engine.State.FreeAndFastWorldPrinters == value) return;
            _engine.State.FreeAndFastWorldPrinters = value;
            if (value) _engine.RequestImmediateGObjectRescan();
            NotifyCheatChanged(nameof(FreeAndFastWorldPrinters), "Ücretsiz & Hızlı Tüm Yazıcılar", value);
        }
    }

    // --- Fizik & Hareket Cheats ---
    public bool SuperJump
    {
        get => _engine.State.SuperJump;
        set
        {
            if (_engine.State.SuperJump == value) return;
            _engine.State.SuperJump = value;
            NotifyCheatChanged(nameof(SuperJump), "Süper Zıplama", value);
        }
    }

    public float JumpMultiplier
    {
        get => _engine.State.JumpMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 1.0f, 4.0f), 1);
            if (Math.Abs(_engine.State.JumpMultiplier - clamped) < 0.001f) return;
            _engine.State.JumpMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(JumpMultiplierText));
            PersistSettings();
        }
    }
    public string JumpMultiplierText => $"{JumpMultiplier:0.0}x";

    public bool SuperSpeed
    {
        get => _engine.State.SuperSpeed;
        set
        {
            if (_engine.State.SuperSpeed == value) return;
            _engine.State.SuperSpeed = value;
            NotifyCheatChanged(nameof(SuperSpeed), "Süper Hız", value);
        }
    }

    public float WalkSpeedMultiplier
    {
        get => _engine.State.WalkSpeedMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 1.0f, 5.0f), 1);
            if (Math.Abs(_engine.State.WalkSpeedMultiplier - clamped) < 0.001f) return;
            _engine.State.WalkSpeedMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(WalkSpeedText));
            PersistSettings();
        }
    }
    public string WalkSpeedText => $"{WalkSpeedMultiplier:0.0}x";

    public float SprintSpeedMultiplier
    {
        get => _engine.State.SprintSpeedMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 1.0f, 4.0f), 1);
            if (Math.Abs(_engine.State.SprintSpeedMultiplier - clamped) < 0.001f) return;
            _engine.State.SprintSpeedMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(SprintSpeedText));
            PersistSettings();
        }
    }
    public string SprintSpeedText => $"{SprintSpeedMultiplier:0.0}x";

    public bool LowGravity
    {
        get => _engine.State.LowGravity;
        set
        {
            if (_engine.State.LowGravity == value) return;
            _engine.State.LowGravity = value;
            NotifyCheatChanged(nameof(LowGravity), "Düşük Yerçekimi", value);
        }
    }

    public float GravityMultiplier
    {
        get => _engine.State.GravityMultiplier;
        set
        {
            float clamped = (float)Math.Round(Math.Clamp(value, 0.1f, 2.0f), 2);
            if (Math.Abs(_engine.State.GravityMultiplier - clamped) < 0.001f) return;
            _engine.State.GravityMultiplier = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(GravityText));
            PersistSettings();
        }
    }
    public string GravityText => $"{GravityMultiplier:0.00}x";

    // --- Görsel İşaretleyici (Read-Only Item Tracer Overlay) ---
    public bool TracerEnabled
    {
        get => _engine.State.TracerEnabled;
        set
        {
            if (_engine.State.TracerEnabled == value) return;
            _engine.State.TracerEnabled = value;
            SyncOverlayVisibility(value);
            NotifyCheatChanged(nameof(TracerEnabled), "Eşya İşaretleyici (Tracer)", value);
        }
    }

    public bool TracerShowLines
    {
        get => _engine.State.TracerShowLines;
        set
        {
            if (_engine.State.TracerShowLines == value) return;
            _engine.State.TracerShowLines = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool TracerShowResources
    {
        get => _engine.State.TracerShowResources;
        set
        {
            if (_engine.State.TracerShowResources == value) return;
            _engine.State.TracerShowResources = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public bool TracerShowPlatformsAndRuby
    {
        get => _engine.State.TracerShowPlatformsAndRuby;
        set
        {
            if (_engine.State.TracerShowPlatformsAndRuby == value) return;
            _engine.State.TracerShowPlatformsAndRuby = value;
            OnPropertyChanged();
            PersistSettings();
        }
    }

    public float TracerMaxDistance
    {
        get => _engine.State.TracerMaxDistance;
        set
        {
            float clamped = MathF.Round(Math.Clamp(value, 25f, 500f));
            if (Math.Abs(_engine.State.TracerMaxDistance - clamped) < 0.5f) return;
            _engine.State.TracerMaxDistance = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TracerMaxDistanceText));
            PersistSettings();
        }
    }

    public string TracerMaxDistanceText => $"{TracerMaxDistance:0} m";
    public string WaypointStatusText => _settings.PinnedWaypoints.Count > 0
        ? $"{_settings.PinnedWaypoints.Count} sabit işaret"
        : "İşaret yok";

    private void PinCurrentLocation()
    {
        if (!_engine.TryGetCurrentPawnPosition(out float x, out float y, out float z))
        {
            ActivityToast = "Konum işaretlemek için oyunda olmalısınız.";
            return;
        }
        int num = _settings.PinnedWaypoints.Count + 1;
        _settings.PinnedWaypoints.Add(new PinnedWaypoint
        {
            Label = $"İşaret #{num}",
            X = x,
            Y = y,
            Z = z
        });
        _engine.SetPinnedWaypoints(_settings.PinnedWaypoints);
        OnPropertyChanged(nameof(WaypointStatusText));
        PersistSettings();
        ActivityToast = $"Konum sabitlendi (İşaret #{num}).";
        if (SoundEnabled) GlobalHotkeyService.PlayToggleSound(true);
    }

    private void ClearWaypoints()
    {
        _settings.PinnedWaypoints.Clear();
        _engine.SetPinnedWaypoints(_settings.PinnedWaypoints);
        OnPropertyChanged(nameof(WaypointStatusText));
        PersistSettings();
        ActivityToast = "Sabit konum işaretleri temizlendi.";
        if (SoundEnabled) GlobalHotkeyService.PlayToggleSound(false);
    }

    private void SyncOverlayVisibility(bool enabled)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (enabled)
            {
                _overlay ??= new TracerOverlayWindow(_engine, () => GlobalHotkeyService.FormatVirtualKey(_hotkeys.GetBinding("TracerEnabled")));
                _overlay.SetOverlayEnabled(true);
            }
            else
            {
                _overlay?.SetOverlayEnabled(false);
            }
        });
    }

    // --- Hotkey Display Labels ---
    private string KeyLabel(string id)
        => _rebindingCheatId == id ? "Tuşa bas..." : GlobalHotkeyService.FormatVirtualKey(_hotkeys.GetBinding(id));

    public string KeyUnlimitedHealth => KeyLabel("UnlimitedHealth");
    public string KeyUnlimitedOxygen => KeyLabel("UnlimitedOxygen");
    public string KeyUnlimitedPower => KeyLabel("UnlimitedPower");
    public string KeyNoFallDamage => KeyLabel("NoFallDamage");
    public string KeyUnlimitedJetpackFuel => KeyLabel("UnlimitedJetpackFuel");
    public string KeyUnlimitedBytes => KeyLabel("UnlimitedBytes");
    public string KeyFastTerrainTool => KeyLabel("FastTerrainTool");
    public string KeyIgnoreTerrainHardness => KeyLabel("IgnoreTerrainHardness");
    public string KeyFastBackpackCraft => KeyLabel("FastBackpackCraft");
    public string KeyFreeBackpackCraft => KeyLabel("FreeBackpackCraft");
    public string KeyFreeAndFastWorldPrinters => KeyLabel("FreeAndFastWorldPrinters");
    public string KeySuperJump => KeyLabel("SuperJump");
    public string KeySuperSpeed => KeyLabel("SuperSpeed");
    public string KeyLowGravity => KeyLabel("LowGravity");
    public string KeyTracerEnabled => KeyLabel("TracerEnabled");

    public bool IsRebinding => _rebindingCheatId is not null;

    public void BeginRebind(string? cheatId)
    {
        if (string.IsNullOrEmpty(cheatId))
            return;

        if (_rebindingCheatId == cheatId)
        {
            CancelRebind();
            return;
        }

        _rebindingCheatId = cheatId;
        _hotkeys.IsPausedForRebind = true;
        ActivityToast = "Yeni kısayol tuşuna basın (Kaldırmak için Backspace, iptal için Esc)...";
        NotifyAllKeyLabels();
    }

    public bool HandlePreviewKeyDown(Key key)
    {
        if (_rebindingCheatId is null)
            return false;

        if (key == Key.Escape)
        {
            CancelRebind();
            return true;
        }

        if (key == Key.Back || key == Key.Delete)
        {
            _hotkeys.SetBinding(_rebindingCheatId, 0);
            ActivityToast = "Kısayol tuşu kaldırıldı.";
            FinishRebind();
            return true;
        }

        Key actual = key == Key.System ? Key.None : key;
        int vk = KeyInterop.VirtualKeyFromKey(actual);
        if (vk <= 0 || vk is 0x10 or 0x11 or 0x12 or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5)
            return true; // Ignore standalone modifier keys

        _hotkeys.SetBinding(_rebindingCheatId, vk);
        ActivityToast = $"Kısayol güncellendi: {GlobalHotkeyService.FormatVirtualKey(vk)}";
        FinishRebind();
        return true;
    }

    private void CancelRebind()
    {
        _rebindingCheatId = null;
        _hotkeys.IsPausedForRebind = false;
        ActivityToast = "Tuş atama iptal edildi.";
        NotifyAllKeyLabels();
    }

    private void FinishRebind()
    {
        _rebindingCheatId = null;
        _hotkeys.IsPausedForRebind = false;
        PersistSettings();
        NotifyAllKeyLabels();
    }

    private void NotifyAllKeyLabels()
    {
        OnPropertyChanged(nameof(IsRebinding));
        OnPropertyChanged(nameof(KeyUnlimitedHealth));
        OnPropertyChanged(nameof(KeyUnlimitedOxygen));
        OnPropertyChanged(nameof(KeyUnlimitedPower));
        OnPropertyChanged(nameof(KeyNoFallDamage));
        OnPropertyChanged(nameof(KeyUnlimitedJetpackFuel));
        OnPropertyChanged(nameof(KeyUnlimitedBytes));
        OnPropertyChanged(nameof(KeyFastTerrainTool));
        OnPropertyChanged(nameof(KeyIgnoreTerrainHardness));
        OnPropertyChanged(nameof(KeyFastBackpackCraft));
        OnPropertyChanged(nameof(KeyFreeBackpackCraft));
        OnPropertyChanged(nameof(KeyFreeAndFastWorldPrinters));
        OnPropertyChanged(nameof(KeySuperJump));
        OnPropertyChanged(nameof(KeySuperSpeed));
        OnPropertyChanged(nameof(KeyLowGravity));
        OnPropertyChanged(nameof(KeyTracerEnabled));
    }

    private void NotifyCheatChanged(string propName, string displayName, bool enabled)
    {
        OnPropertyChanged(propName);
        OnPropertyChanged(nameof(ActiveCheatCount));
        OnPropertyChanged(nameof(ActiveCheatBadge));
        ActivityToast = $"{displayName}: {(enabled ? "AÇIK" : "KAPALI")}";
        if (SoundEnabled)
            GlobalHotkeyService.PlayToggleSound(enabled);
    }

    private void OnHotkeyTriggered(string cheatId)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            switch (cheatId)
            {
                case "UnlimitedHealth": UnlimitedHealth = !UnlimitedHealth; break;
                case "UnlimitedOxygen": UnlimitedOxygen = !UnlimitedOxygen; break;
                case "UnlimitedPower": UnlimitedPower = !UnlimitedPower; break;
                case "NoFallDamage": NoFallDamage = !NoFallDamage; break;
                case "UnlimitedJetpackFuel": UnlimitedJetpackFuel = !UnlimitedJetpackFuel; break;
                case "UnlimitedBytes": UnlimitedBytes = !UnlimitedBytes; break;
                case "FastTerrainTool": FastTerrainTool = !FastTerrainTool; break;
                case "IgnoreTerrainHardness": IgnoreTerrainHardness = !IgnoreTerrainHardness; break;
                case "FastBackpackCraft": FastBackpackCraft = !FastBackpackCraft; break;
                case "FreeBackpackCraft": FreeBackpackCraft = !FreeBackpackCraft; break;
                case "FreeAndFastWorldPrinters": FreeAndFastWorldPrinters = !FreeAndFastWorldPrinters; break;
                case "SuperJump": SuperJump = !SuperJump; break;
                case "SuperSpeed": SuperSpeed = !SuperSpeed; break;
                case "LowGravity": LowGravity = !LowGravity; break;
                case "TracerEnabled": TracerEnabled = !TracerEnabled; break;
            }
        });
    }

    private void OnTelemetryUpdated(TrainerTelemetry t)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            IsAttached = t.IsAttached;
            IsInWorld = t.IsInWorld;
            IsAuthority = t.IsAuthority;
            IsMultiplayerClient = t.IsAttached && t.IsInWorld && !t.IsAuthority;
            ClientWarningText = IsMultiplayerClient
                ? $"Çok oyunculu sunucuya istemci olarak bağlısınız ({t.PlayerCount} oyuncu). Sağlık, düşme hasarı, öğe/kaynak oluşturma, bedava üretim, Bayt ve Jetpack yakıtı sunucu tarafından hesaplandığı için yalnızca Tek Oyunculu (veya kendi host ettiğiniz) oyunda çalışır."
                : string.Empty;

            StatusMessage = t.StatusMessage;
            ConnectionLabel = !t.IsAttached
                ? "OYUN BEKLENİYOR"
                : !t.IsInWorld
                    ? "BAĞLI • MENÜ"
                    : t.IsAuthority ? "BAĞLI • TEK OYUNCULU / HOST" : "BAĞLI • SUNUCU İSTEMCİSİ";

            if (!string.IsNullOrEmpty(t.GameVersion))
                GameVersion = $"v{t.GameVersion} • Steam";

            WorldSummary = !t.IsAttached
                ? "Astroneer'ı Steam üzerinden başlattığınızda otomatik bağlanır"
                : t.IsInWorld
                    ? t.IsAuthority
                        ? $"Aktif Kayıt (Host) • {t.ResolveMethod} • {ActiveCheatBadge}"
                        : $"Çok Oyunculu İstemci ({t.PlayerCount} oyuncu) • Sunucu yetkisi gerekli özellikler devre dışı"
                    : "Kayıt yüklendiğinde tüm modüller etkinleşir";

            BytesDisplay = t.IsAttached ? $"{Math.Round(t.BytesBalance):N0}" : "—";
            OxygenDisplay = t.IsInWorld ? $"%{Math.Round(t.OxygenPercent)}" : "—";
            BatteryDisplay = t.IsInWorld ? $"%{Math.Round(t.BatteryPercent)}" : "—";

            if (!_heroLoaded && !string.IsNullOrEmpty(t.GameInstallDir))
                TryLoadSplashImage(Path.Combine(t.GameInstallDir, "Astro", "Content", "Splash", "Splash.bmp"));
        });
    }

    private void TriggerSpawn(string displayName, string itemTypeClass, int count, bool packaged)
    {
        if (!IsAttached || !IsInWorld)
        {
            ActivityToast = "Öğe/Kaynak oluşturmak için bir oyun kaydında olmalısınız.";
            return;
        }
        if (!IsAuthority)
        {
            ActivityToast = "Öğe/Kaynak oluşturma yalnızca Tek Oyunculu (veya kendi host ettiğiniz) kayıtta çalışır.";
            return;
        }

        ActivityToast = $"{displayName} oluşturuluyor...";
        _engine.QueueSpawn(displayName, itemTypeClass, count, packaged);
    }

    private void OnSpawnCompleted(bool success, string message)
    {
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            ActivityToast = message;
            if (SoundEnabled)
                GlobalHotkeyService.PlayToggleSound(success);
        });
    }

    private void DisableAll()
    {
        _overlay?.SetOverlayEnabled(false);
        _engine.DisableAllCheatsAndRestore();
        OnPropertyChanged(string.Empty);
        ActivityToast = "Tüm hileler kapatıldı ve varsayılan değerler geri yüklendi.";
        if (SoundEnabled)
            GlobalHotkeyService.PlayToggleSound(false);
    }

    private void LaunchAstroneerSteam()
    {
        try
        {
            Process.Start(new ProcessStartInfo("steam://rungameid/361420") { UseShellExecute = true });
            ActivityToast = "Steam üzerinden Astroneer başlatılıyor...";
        }
        catch (Exception ex)
        {
            ActivityToast = $"Oyun başlatılamadı: {ex.Message}";
        }
    }

    private void TryLoadSplashFromCommonSteamPaths()
    {
        string[] candidates =
        [
            @"D:\SteamLibrary\steamapps\common\ASTRONEER\Astro\Content\Splash\Splash.bmp",
            @"C:\Program Files (x86)\Steam\steamapps\common\ASTRONEER\Astro\Content\Splash\Splash.bmp",
            @"E:\SteamLibrary\steamapps\common\ASTRONEER\Astro\Content\Splash\Splash.bmp"
        ];
        foreach (string p in candidates)
        {
            if (TryLoadSplashImage(p))
                break;
        }
    }

    private bool TryLoadSplashImage(string path)
    {
        try
        {
            if (!File.Exists(path))
                return false;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.DecodePixelWidth = 960;
            bmp.EndInit();
            bmp.Freeze();
            HeroBannerImage = bmp;
            _heroLoaded = true;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        OnPropertyChanged(propName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propName));

    public void Dispose()
    {
        _overlay?.ShutdownOverlay();
        _overlay = null;
        _engine.TelemetryUpdated -= OnTelemetryUpdated;
        _engine.SpawnCompleted -= OnSpawnCompleted;
        _hotkeys.HotkeyTriggered -= OnHotkeyTriggered;
        _hotkeys.Dispose();
        _engine.Dispose();
    }
}
