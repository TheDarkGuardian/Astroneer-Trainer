using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using AstroneerTrainer.Engine;

namespace AstroneerTrainer.Overlay;

public partial class TracerOverlayWindow : Window
{
    private readonly AstroneerCheatEngine _engine;
    private readonly Func<string> _hotkeyLabelProvider;
    private readonly Stopwatch _frameTimer = Stopwatch.StartNew();
    private readonly uint _selfPid = (uint)Environment.ProcessId;

    private bool _running;
    private uint _cachedGamePid;
    private IntPtr _cachedGameHwnd;
    private long _lastWindowProbeMs;
    private long _lastRenderMs;

    public TracerOverlayWindow(AstroneerCheatEngine engine, Func<string> hotkeyLabelProvider)
    {
        InitializeComponent();
        _engine = engine;
        _hotkeyLabelProvider = hotkeyLabelProvider;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            long ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
            ex |= NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
            NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));
        }
    }

    public void SetOverlayEnabled(bool enabled)
    {
        if (enabled == _running)
            return;

        _running = enabled;
        if (enabled)
        {
            if (!IsVisible)
                Show();
            CompositionTarget.Rendering += OnCompositionRendering;
        }
        else
        {
            CompositionTarget.Rendering -= OnCompositionRendering;
            CanvasSurface.UpdateFrame(null, false, string.Empty);
            if (IsVisible)
                Hide();
        }
    }

    private void OnCompositionRendering(object? sender, EventArgs e)
    {
        if (!_running)
            return;

        long nowMs = _frameTimer.ElapsedMilliseconds;
        // ~60 FPS cap to stay butter-smooth without wasting CPU on 144Hz+ displays
        if (nowMs - _lastRenderMs < 15)
            return;
        _lastRenderMs = nowMs;

        TracerFrame frame = _engine.SampleTracerFrame();
        if (!frame.IsActive || frame.GameProcessId == 0)
        {
            CanvasSurface.UpdateFrame(null, false, string.Empty);
            return;
        }

        // Refresh game HWND periodically or when PID changes
        if (_cachedGamePid != frame.GameProcessId ||
            _cachedGameHwnd == IntPtr.Zero ||
            !NativeMethods.IsWindowVisible(_cachedGameHwnd) ||
            nowMs - _lastWindowProbeMs > 1000)
        {
            _cachedGamePid = frame.GameProcessId;
            _cachedGameHwnd = FindGameWindow(frame.GameProcessId);
            _lastWindowProbeMs = nowMs;
        }

        if (_cachedGameHwnd == IntPtr.Zero || NativeMethods.IsIconic(_cachedGameHwnd))
        {
            CanvasSurface.UpdateFrame(null, false, string.Empty);
            return;
        }

        // Only render over Astroneer (or when Trainer itself is focused) so Alt-Tab to browser/Discord stays clean
        IntPtr fg = NativeMethods.GetForegroundWindow();
        if (fg != IntPtr.Zero)
        {
            NativeMethods.GetWindowThreadProcessId(fg, out uint fgPid);
            if (fgPid != frame.GameProcessId && fgPid != _selfPid)
            {
                CanvasSurface.UpdateFrame(null, false, string.Empty);
                return;
            }
        }

        if (!SyncBoundsToGameClient(_cachedGameHwnd))
        {
            CanvasSurface.UpdateFrame(null, false, string.Empty);
            return;
        }

        CanvasSurface.UpdateFrame(frame, _engine.State.TracerShowLines, _hotkeyLabelProvider());
    }

    private bool SyncBoundsToGameClient(IntPtr gameHwnd)
    {
        if (!NativeMethods.GetClientRect(gameHwnd, out NativeMethods.RECT clientRect))
            return false;

        int physW = clientRect.Right - clientRect.Left;
        int physH = clientRect.Bottom - clientRect.Top;
        if (physW < 100 || physH < 100)
            return false;

        var topLeft = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(gameHwnd, ref topLeft))
            return false;

        double scaleX = 1.0, scaleY = 1.0;
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            Matrix m = source.CompositionTarget.TransformFromDevice;
            scaleX = m.M11;
            scaleY = m.M22;
        }

        double dipLeft = topLeft.X * scaleX;
        double dipTop = topLeft.Y * scaleY;
        double dipW = physW * scaleX;
        double dipH = physH * scaleY;

        if (Math.Abs(Left - dipLeft) > 0.5) Left = dipLeft;
        if (Math.Abs(Top - dipTop) > 0.5) Top = dipTop;
        if (Math.Abs(Width - dipW) > 0.5) Width = dipW;
        if (Math.Abs(Height - dipH) > 0.5) Height = dipH;

        return true;
    }

    private static IntPtr FindGameWindow(uint targetPid)
    {
        IntPtr found = IntPtr.Zero;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
                return true;

            NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid != targetPid)
                return true;

            int len = NativeMethods.GetWindowTextLengthW(hwnd);
            if (len <= 0)
                return true;

            var sb = new StringBuilder(len + 1);
            NativeMethods.GetWindowTextW(hwnd, sb, sb.Capacity);
            if (sb.ToString().Contains("ASTRONEER", StringComparison.OrdinalIgnoreCase))
            {
                found = hwnd;
                return false;
            }
            return true;
        }, IntPtr.Zero);

        return found;
    }

    public void ShutdownOverlay()
    {
        SetOverlayEnabled(false);
        Close();
    }
}
