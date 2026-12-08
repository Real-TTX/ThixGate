using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;
using Mat.Remote.Contracts.Desk;
using ThixGate.Controls;
using ThixGate.Core.Business;
using ThixGate.Core.Models;
using ThixGate.Dialogs;

namespace ThixGate.Sessions;

/// <summary>
/// A session of a <see cref="ConnectionProtocol.Desk"/> connection (Desk-ID @ Konto): the same viewer as every remote desktop - the picture,
/// pointer, keys, status bar, full screen - and the conversation with the other computer before the first picture, shown as states:
/// "Verbinde …", the password (a dialog), "Warte auf Bestätigung am anderen PC …", and - when the person there says no - "Abgelehnt".
/// <para>
/// The mode (Desk-API step 10): "Steuern" or "Nur ansehen". A badge in the bar says which one is on (amber: only watching, green: controlling), next to the direction
/// ("Sie sehen" / "Sie steuern" - a desk session always goes outward), and while watching a button "Steuerung anfordern" asks the person at the other computer; their answer, or taking
/// control back, shows as a notice at the bottom of the picture. A computer that cannot do "Nur ansehen" is said so in words, with "Stattdessen steuern".
/// </para>
/// </summary>
public sealed partial class SessionView
{
    private bool IsDesk => _connection.Protocol.IsDesk();

    private readonly StatePill _modePill = new() { IsVisible = false };
    private readonly Button _requestControl = Ui.Button("key", "Steuerung anfordern", "MatButton.Primary");
    private readonly Button _controlInstead = Ui.Button("key", "Stattdessen steuern", "MatButton.Primary");
    private readonly InfoBar _notice = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 560, Margin = new Thickness(16), IsHitTestVisible = false };
    private readonly DispatcherTimer _noticeTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly MenuItem _requestItem = new();
    private IconLabel _routeLabel = new();
    private TextBlock? _fullRoute;
    private string? _deskMode;
    private bool _deskForceControl;

    /// <summary>The mode the desk session is in ("view" / "control"); null: not a desk session, or not connected yet (tabs, tests).</summary>
    public string? DeskMode => _deskMode;

    /// <summary>The direction and the mode in words ("Sie steuern Kasse", "Sie sehen Kasse"); null for what is no desk session or has no mode yet.</summary>
    public string? DirectionText => !IsDesk || _deskMode is null || !_isConnected ? null : $"{(_deskMode == DeskModes.View ? "Sie sehen" : "Sie steuern")} {_connection.Name}";

    /// <summary>The badge of the mode (tests).</summary>
    internal StatePill ModePill => _modePill;

    /// <summary>"Steuerung anfordern" (tests).</summary>
    internal Button RequestControlButton => _requestControl;

    /// <summary>"Stattdessen steuern", offered when the other computer cannot be only watched (tests).</summary>
    internal Button ControlInsteadButton => _controlInstead;

    /// <summary>The notice at the bottom of the picture (tests).</summary>
    internal InfoBar Notice => _notice;

    // What only a desk session has: the badge, "Steuerung anfordern", the notice - built with the view.
    private void InitDesk()
    {
        _modePill.IsVisible = false;
        _requestControl.IsVisible = false;
        _controlInstead.IsVisible = false;
        _controlInstead.HorizontalAlignment = HorizontalAlignment.Center;
        _requestControl.Click += (_, _) => RequestControl();
        _controlInstead.Click += (_, _) =>
        {
            _deskForceControl = true;
            Start();
        };
        _noticeTimer.Tick += (_, _) =>
        {
            _noticeTimer.Stop();
            _notice.Hide();
        };
        _requestItem.Header = "Steuerung anfordern";
        _requestItem.Icon = new IconLabel { Icon = "key" };
        _requestItem.IsVisible = IsDesk;
        _requestItem.Click += (_, _) => RequestControl();
        AutomationProperties.SetName(_modePill, "Modus der Sitzung");
        AutomationProperties.SetName(_notice, "Hinweis zur Steuerung");
    }

    // A session starts (forgetEverything) or ends: the mode of the one before is not the mode of this one, and nothing can be asked of a computer that is gone.
    private void ResetDesk(bool forgetEverything)
    {
        _requestControl.IsVisible = false;
        _requestItem.IsEnabled = false;
        if (forgetEverything)
        {
            _controlInstead.IsVisible = false;
            _deskMode = null;
            _modePill.IsVisible = false;
            _notice.Hide();
        }
    }

    /// <summary>"Steuerung anfordern": asks the person at the other computer (their answer comes as a notice); only while watching.</summary>
    internal void RequestControl()
    {
        if (_backend is MatgateScreen { } screen && screen.RequestControl())
        {
            UpdateDeskMode();
            ShowNotice("Die Person am anderen PC wird gefragt, ob du steuern darfst … Bis sie antwortet, siehst du nur zu.", InfoSeverity.Info);
        }
    }

    private void ShowNotice(string message, InfoSeverity severity)
    {
        _notice.Margin = new Thickness(16);
        _notice.Show(message, severity);
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }

    private void DeskModeChanged(DeskModeChange change)
    {
        _deskMode = change.Mode;
        UpdateDeskMode();
        if (MatgateScreen.ModeText(change.Reason) is { } words)
        {
            ShowNotice(words, change.Reason == DeskModeReasons.Granted ? InfoSeverity.Success : InfoSeverity.Warning);
        }

        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    // The badge, the button and the words of the direction follow the mode.
    private void UpdateDeskMode()
    {
        if (!IsDesk || _deskMode is not { } mode)
        {
            return;
        }

        var watching = mode == DeskModes.View;
        _modePill.IsVisible = true;
        if (watching)
        {
            _modePill.Show("Nur ansehen", "eye", Tone.Warning);
        }
        else
        {
            _modePill.Show("Steuern", "keyboard", Tone.Success);
        }

        var asked = _backend is MatgateScreen { ControlRequested: true };
        _requestControl.IsVisible = watching && _backend is MatgateScreen { } screen && (screen.CanRequestControl || asked);
        _requestControl.IsEnabled = !asked;
        _requestControl.Content = new IconLabel { Icon = asked ? "clock" : "key", Text = asked ? "Warte auf Antwort …" : "Steuerung anfordern" };
        _requestItem.IsEnabled = watching && !asked;
        var direction = watching ? "Sie sehen" : "Sie steuern";
        _routeLabel.Icon = watching ? "eye" : "arrow-right";
        _routeLabel.Text = direction;
        var account = DeskServers.Resolve(_connection.DeskAccountId, _connection.DeskServerUrl)?.Name ?? "Desk-Server";
        var full = $"{direction} {_connection.Name} – über {account}";
        ToolTip.SetTip(_route, full);
        AutomationProperties.SetName(_route, full);
        if (_fullRoute is not null)
        {
            _fullRoute.Text = $"Desk · {direction}";
        }
    }

    // The other computer cannot only be watched (a program of before the modes): the session says so and offers to control it instead.
    private void OfferControlInstead()
    {
        _controlInstead.IsVisible = true;
    }

    /// <summary>What the message in the middle of the picture says (tests).</summary>
    internal string OverlayText => _overlay.IsVisible ? _overlay.Text ?? "" : "";

    private DeskScreenCallbacks DeskCallbacks() => new()
    {
        AskPassword = AskDeskPasswordAsync,
        PhaseChanged = phase => Ui.Post(() => ShowPhase(phase)),
        ModeChanged = change => Ui.Post(() => DeskModeChanged(change)),
    };

    private async Task<string?> AskDeskPasswordAsync(DeskPasswordPrompt prompt, CancellationToken cancellationToken) =>
        await Dispatcher.UIThread.InvokeAsync(() => PasswordDialog.AskAsync(Ui.WindowOf(this), _connection.Name, prompt, cancellationToken));

    /// <summary>The other computer (or the server) said no: "Abgelehnt" when the person there declined, else what went wrong.</summary>
    private void Denied(DeskDeniedException exception)
    {
        _isConnected = false;
        StopStatus();
        _reconnect.IsVisible = true;
        var word = exception.Reason switch
        {
            DeskDeniedReasons.Password => "Kennwort falsch",
            DeskDeniedReasons.Busy => "Besetzt",
            DeskDeniedReasons.Gone => "Nicht erreichbar",
            DeskDeniedReasons.Timeout => "Keine Antwort",
            DeskDeniedReasons.ViewUnsupported => "Nur ansehen nicht möglich",
            _ => "Abgelehnt",
        };
        ShowState(word, "x-circle", Tone.Danger, exception.Message);
        if (exception.Reason == DeskDeniedReasons.ViewUnsupported)
        {
            OfferControlInstead();
        }
    }

    // The conversation with the other computer, step by step.
    private void ShowPhase(DeskPhase phase)
    {
        var id = Protocols.Address(_connection);
        switch (phase)
        {
            case DeskPhase.Connecting:
                ShowState("Verbinde …", "refresh", Tone.Accent, $"Verbinde mit {id} über {RouteText()} …");
                break;
            case DeskPhase.Greeting:
                ShowState("Verbinde …", "refresh", Tone.Accent, $"Der andere PC {id} wird gefragt …");
                break;
            case DeskPhase.PasswordNeeded:
                ShowState("Kennwort", "key", Tone.Accent, "Das Kennwort steht auf dem Bildschirm des anderen PCs.");
                break;
            case DeskPhase.WaitingForConfirmation:
                ShowState("Warte auf Bestätigung", "clock", Tone.Warning, "Warte auf Bestätigung am anderen PC … Die Person dort muss den Zugriff zulassen.");
                break;
            case DeskPhase.Opening:
                ShowState("Öffne Bild", "refresh", Tone.Accent, "Zugelassen – das Bild wird geöffnet …");
                break;
        }
    }
}
