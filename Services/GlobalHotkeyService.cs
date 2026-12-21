using AstroneerTrainer.Engine;

namespace AstroneerTrainer.Services;

public sealed class GlobalHotkeyService : IDisposable
{
    private readonly Dictionary<string, int> _bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<int, bool> _wasDown = new();
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private Task? _pollTask;

    public volatile bool IsPausedForRebind;
    public event Action<string>? HotkeyTriggered;

    public void SetBinding(string cheatId, int virtualKey)
    {
        lock (_lock)
        {
            // Prevent duplicate key binding across cheats
            if (virtualKey != 0)
            {
                foreach (var kv in _bindings.Where(k => k.Value == virtualKey && k.Key != cheatId).ToList())
                    _bindings[kv.Key] = 0;
            }
            _bindings[cheatId] = virtualKey;
            _wasDown[virtualKey] = (NativeMethods.GetAsyncKeyState(virtualKey) & 0x8000) != 0;
        }
    }

    public int GetBinding(string cheatId)
    {
        lock (_lock)
        {
            return _bindings.GetValueOrDefault(cheatId, 0);
        }
    }

    public Dictionary<string, int> SnapshotBindings()
    {
        lock (_lock)
        {
            return new Dictionary<string, int>(_bindings, StringComparer.Ordinal);
        }
    }

    public void Start()
    {
        if (_pollTask is not null)
            return;
        _cts = new CancellationTokenSource();
        _pollTask = Task.Run(() => PollLoopAsync(_cts.Token));
    }

    private async Task PollLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!IsPausedForRebind)
                {
                    List<string>? fired = null;
                    lock (_lock)
                    {
                        foreach (var (cheatId, vk) in _bindings)
                        {
                            if (vk <= 0)
                                continue;

                            bool down = (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;
                            bool prev = _wasDown.GetValueOrDefault(vk, false);
                            _wasDown[vk] = down;

                            if (down && !prev)
                            {
                                fired ??= new List<string>();
                                fired.Add(cheatId);
                            }
                        }
                    }

                    if (fired is not null)
                    {
                        foreach (string id in fired)
                            HotkeyTriggered?.Invoke(id);
                    }
                }

                await Task.Delay(35, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                try { await Task.Delay(150, ct); } catch { break; }
            }
        }
    }

    public static void PlayToggleSound(bool enabled)
    {
        Task.Run(() =>
        {
            try
            {
                NativeMethods.Beep(enabled ? 880u : 520u, 45u);
            }
            catch
            {
                // Ignore audio errors
            }
        });
    }

    public static string FormatVirtualKey(int vk)
    {
        if (vk <= 0) return "—";
        if (vk >= 0x70 && vk <= 0x7B) return $"F{vk - 0x6F}";
        if (vk >= 0x60 && vk <= 0x69) return $"Num {vk - 0x60}";
        if (vk >= 0x30 && vk <= 0x39) return ((char)vk).ToString();
        if (vk >= 0x41 && vk <= 0x5A) return ((char)vk).ToString();

        return vk switch
        {
            0x2D => "Ins",
            0x2E => "Del",
            0x24 => "Home",
            0x23 => "End",
            0x21 => "PgUp",
            0x22 => "PgDn",
            0x6A => "Num *",
            0x6B => "Num +",
            0x6D => "Num -",
            0x6E => "Num .",
            0x6F => "Num /",
            0xBB => "+",
            0xBD => "-",
            0xDB => "[",
            0xDD => "]",
            _ => $"0x{vk:X2}"
        };
    }

    public void Dispose()
    {
        try
        {
            _cts?.Cancel();
            _pollTask?.Wait(300);
        }
        catch
        {
            // Ignore shutdown races
        }
        _cts?.Dispose();
    }
}
