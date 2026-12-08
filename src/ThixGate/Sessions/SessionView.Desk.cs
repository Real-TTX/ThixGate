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
/// </summary>
public sealed partial class SessionView
{
    private bool IsDesk => _connection.Protocol.IsDesk();

    /// <summary>What the message in the middle of the picture says (tests).</summary>
    internal string OverlayText => _overlay.IsVisible ? _overlay.Text ?? "" : "";

    private DeskScreenCallbacks DeskCallbacks() => new()
    {
        AskPassword = AskDeskPasswordAsync,
        PhaseChanged = phase => Ui.Post(() => ShowPhase(phase)),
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
            _ => "Abgelehnt",
        };
        ShowState(word, "x-circle", Tone.Danger, exception.Message);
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
