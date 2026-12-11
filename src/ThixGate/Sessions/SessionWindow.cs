using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using MatDesktop;
using ThixGate.Controls;
using ThixGate.Core.Models;
using ThixGate.Core.Platform;

namespace ThixGate.Sessions;

/// <summary>
/// A window of its own around one <see cref="SessionView"/>: when the settings say "Eigenes Fenster" or "Vollbild", when a tab was undocked, or
/// for full screen. Closing it ends the session (after asking, when the setting says so); "Andocken" gives the session back to the main window.
/// </summary>
public sealed class SessionWindow : Window
{
    private bool _closeConfirmed;
    private bool _handedOver;
    private bool _restoreFullScreen;
    private bool _minimizing;

    // A desk session says its direction and mode in the title ("Sie steuern Kasse – Desk – ThixGate").
    private static string TitleOf(SessionView view, string protocol) => $"{view.DirectionText ?? view.Connection.Name} – {protocol} – {Core.Infrastructure.AppInfo.DisplayName}";

    internal SessionWindow(SessionView view)
    {
        View = view;
        var (protocol, _) = Protocols.Of(view.Connection.Protocol);
        Title = TitleOf(view, protocol);
        EventHandler retitle = (_, _) => Ui.Post(() => Title = TitleOf(view, protocol));
        view.StateChanged += retitle;
        Closed += (_, _) => view.StateChanged -= retitle;
        Icon = Ui.AppIcon;
        Width = 1280;
        Height = 800;
        MinWidth = 640;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Use(BackgroundProperty, "Mat.Surface");
        view.IsDocked = false;
        view.MinimizeRequested += Minimize;
        // Moved onto a monitor with another scaling: a span is put on its pixels again.
        ScalingChanged += (_, _) => FitSpan();
        Content = view;
    }

    /// <summary>
    /// The bar's "Minimieren". Out of full screen it stays full screen: on Windows the window is minimized as the task bar does it (Avalonia
    /// would first leave full screen and pass through a normal window); elsewhere the passing states do not count as leaving it.
    /// </summary>
    private void Minimize(object? sender, EventArgs e)
    {
        _restoreFullScreen |= WindowState == WindowState.FullScreen || Spanned.Count > 0;
        if (WindowState == WindowState.FullScreen && TryGetPlatformHandle() is { } handle && WindowActivation.Minimize(handle.Handle))
        {
            return;
        }

        _minimizing = true;
        try
        {
            WindowState = WindowState.Minimized;
        }
        finally
        {
            _minimizing = false;
        }
    }

    /// <summary>
    /// A full screen brought back from the task bar goes exactly onto its monitor again: while it was minimized, Avalonia's layout gave
    /// Windows a size with a window frame (it does not count a minimized window as full screen), and Windows restores that size.
    /// </summary>
    private void FitFullScreen()
    {
        if (WindowState != WindowState.FullScreen || Screens.ScreenFromWindow(this) is not { } screen || TryGetPlatformHandle() is not { } handle)
        {
            return;
        }

        var bounds = screen.Bounds;
        WindowActivation.Place(handle.Handle, bounds.X, bounds.Y, bounds.Width, bounds.Height);
    }

    /// <summary>The session in this window.</summary>
    public SessionView View { get; }

    /// <summary>The open sessions that are in windows of their own (tests).</summary>
    public static IReadOnlyList<SessionWindow> OpenSessions => [.. SessionHub.Windows];

    /// <summary>Opens a connection's session in a window of its own (tests, the end-to-end runs), whatever the settings say.</summary>
    public static SessionWindow Show(RemoteConnection connection) => SessionHub.OpenInWindow(connection);

    public bool IsConnected => View.IsConnected;

    public bool HasPicture => View.HasPicture;

    public PixelSize PictureSize => View.PictureSize;

    public string StateText => View.StateText;

    public string? LastDrawError => View.LastDrawError;

    public int Draws => View.Draws;

    public int Misses => View.Misses;

    /// <summary>Over these monitors (a desktop over several monitors, or one chosen monitor) instead of a normal window; empty: none.</summary>
    public IReadOnlyList<Matgate.Display.ScreenMonitor> Spanned { get; private set; } = [];

    public void ToggleFullScreen()
    {
        if (Spanned.Count > 0)
        {
            Unspan();
            return;
        }

        WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
    }

    /// <summary>
    /// Covers these monitors. One monitor: the window moves onto it and goes into the system's full screen (which fills that monitor
    /// exactly, whatever its shape and scaling). Several: a frameless window over their rectangle, sized in pixels
    /// (<see cref="FitSpan"/>), with the connection bar in the middle of the main one.
    /// </summary>
    public void Span(IReadOnlyList<Matgate.Display.ScreenMonitor> monitors)
    {
        if (monitors.Count == 0)
        {
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        if (monitors.Count == 1)
        {
            var monitor = monitors[0];
            Spanned = [];
            WindowState = WindowState.Normal;
            Position = new PixelPoint(monitor.Left + monitor.Width / 4, monitor.Top + monitor.Height / 4);
            WindowState = WindowState.FullScreen;
            Activate();
            return;
        }

        Spanned = monitors;
        WindowState = WindowState.Normal;
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        MinWidth = 0;
        MinHeight = 0;
        FitSpan();
        View.IsFullScreen = true;
        Activate();
    }

    /// <summary>The rectangle of the spanned monitors in pixels (left, top, width, height).</summary>
    internal static (int Left, int Top, int Width, int Height) SpanBounds(IReadOnlyList<Matgate.Display.ScreenMonitor> monitors)
    {
        var left = monitors.Min(monitor => monitor.Left);
        var top = monitors.Min(monitor => monitor.Top);
        return (left, top, monitors.Max(monitor => monitor.Left + monitor.Width) - left, monitors.Max(monitor => monitor.Top + monitor.Height) - top);
    }

    /// <summary>
    /// Puts the spanned window on its monitors' pixels. The window's size is in its own units at the scaling it has NOW - which changes
    /// once Windows moved it onto a monitor with another scaling (and then also suggests another size) - so this runs again whenever
    /// the scaling changes. The bar's middle: the middle of the main monitor of the span (else of the first).
    /// </summary>
    private void FitSpan()
    {
        if (Spanned.Count == 0)
        {
            return;
        }

        var (left, top, width, height) = SpanBounds(Spanned);
        var scaling = RenderScaling > 0 ? RenderScaling : 1;
        Position = new PixelPoint(left, top);
        Width = width / scaling;
        Height = height / scaling;
        var main = Spanned.FirstOrDefault(monitor => monitor.Primary) ?? Spanned[0];
        View.FullBarCentre = (main.Left - left + main.Width / 2.0) / scaling;
    }

    private void Unspan()
    {
        Spanned = [];
        View.FullBarCentre = null;
        SystemDecorations = SystemDecorations.Full;
        CanResize = true;
        MinWidth = 640;
        MinHeight = 420;
        Width = 1280;
        Height = 800;
        View.IsFullScreen = false;
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is not null)
        {
            var area = screen.WorkingArea;
            Position = new PixelPoint(area.X + (int)((area.Width - 1280 * screen.Scaling) / 2), area.Y + (int)((area.Height - 800 * screen.Scaling) / 2));
        }
    }

    /// <summary>Minimized out of full screen (or a span): brought back, it is full screen again.</summary>
    internal bool RestoresFullScreen => _restoreFullScreen;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != WindowStateProperty)
        {
            return;
        }

        var (before, now) = change.GetOldAndNewValue<WindowState>();
        // Minimizing is not leaving full screen: the session stays full screen - still "from its tab" - and comes back the same way, on
        // the same monitor (or over the same monitors), as in Microsoft's client. The states a window passes while it is being minimized
        // (Avalonia: full screen → normal → minimized) do not count.
        if (now == WindowState.Minimized)
        {
            _restoreFullScreen |= before == WindowState.FullScreen || Spanned.Count > 0;
            return;
        }

        if (_minimizing)
        {
            return;
        }

        if (before == WindowState.Minimized && _restoreFullScreen)
        {
            _restoreFullScreen = false;
            Dispatcher.UIThread.Post(() =>
            {
                if (WindowState == WindowState.Minimized)
                {
                    return;
                }

                if (Spanned.Count > 0)
                {
                    FitSpan();
                    return;
                }

                WindowState = WindowState.FullScreen;
                FitFullScreen();
            });
            return;
        }

        _restoreFullScreen = false;
        if (Spanned.Count == 0)
        {
            View.IsFullScreen = WindowState == WindowState.FullScreen;
        }
    }

    /// <summary>The session goes elsewhere (docked): the window closes without ending it.</summary>
    internal void HandOver()
    {
        _handedOver = true;
        View.MinimizeRequested -= Minimize;
        View.IsFullScreen = false;
        Content = null;
        // This window's layout pass runs now, before the session is laid out in the main window (else Avalonia throws: wrong LayoutManager).
        UpdateLayout();
        Close();
    }

    /// <summary>The application ends: close without asking.</summary>
    internal void CloseNow()
    {
        _closeConfirmed = true;
        Close();
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);
        if (_handedOver)
        {
            return;
        }

        if (!_closeConfirmed)
        {
            e.Cancel = true;
            if (await View.ConfirmCloseAsync())
            {
                _closeConfirmed = true;
                Close();
            }

            return;
        }

        SessionHub.Ended(View);
    }
}
