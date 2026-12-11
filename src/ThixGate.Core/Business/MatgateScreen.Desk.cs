using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mat.Remote.Contracts.Desk;
using Matgate.Display;
using ThixGate.Core.Infrastructure;
using ThixGate.Core.Models;

namespace ThixGate.Core.Business;

/// <summary>Where a desk session is on its way to the picture (the handshake of the Desk-API v1).</summary>
public enum DeskPhase
{
    /// <summary>The socket to the server is being opened.</summary>
    Connecting,

    /// <summary>The server is reached; the other computer has been greeted and has not answered yet.</summary>
    Greeting,

    /// <summary>The other computer wants the session password.</summary>
    PasswordNeeded,

    /// <summary>The password (if one was asked for) is sent: the person at the other computer is asked "Zulassen?".</summary>
    WaitingForConfirmation,

    /// <summary>The person said yes; the picture is being opened.</summary>
    Opening,

    /// <summary>The picture runs.</summary>
    Open,
}

/// <summary>The other computer (or the server) refused the session; <see cref="Reason"/> is one of <see cref="DeskDeniedReasons"/>.</summary>
public sealed class DeskDeniedException(string reason, string message) : Exception(message)
{
    public string Reason { get; } = reason;

    /// <summary>The person at the other computer said no (as opposed to a wrong password, a busy or a vanished computer).</summary>
    public bool IsDeclined => Reason == DeskDeniedReasons.Declined;
}

/// <summary>What the other computer asks for: the password of its session; <paramref name="Failed"/> after a wrong one.</summary>
public sealed record DeskPasswordPrompt(bool Failed, int? AttemptsLeft);

/// <summary>
/// The mode of a desk session changed (Desk-API step 10): <see cref="Mode"/> is <see cref="DeskModes.View"/> or <see cref="DeskModes.Control"/>, <see cref="Reason"/> one of
/// <see cref="DeskModeReasons"/> ("start" when the session begins in it; "granted", "revoked", "declined", "timeout", "unsupported", "notallowed" after a request or when the
/// person at the other computer took control back).
/// </summary>
public sealed record DeskModeChange(string Mode, string Reason);

/// <summary>What a desk session asks of the app that shows it.</summary>
public sealed class DeskScreenCallbacks
{
    /// <summary>The password of the session, typed by the user; null when the user gave up.</summary>
    public required Func<DeskPasswordPrompt, CancellationToken, Task<string?>> AskPassword { get; init; }

    /// <summary>The session moved on (any thread).</summary>
    public Action<DeskPhase>? PhaseChanged { get; init; }

    /// <summary>The mode changed, or a request for control was answered (any thread).</summary>
    public Action<DeskModeChange>? ModeChanged { get; init; }
}

/// <summary>
/// The desk mode of <see cref="MatgateScreen"/>: a computer shown through a desk server (Desk-API v1, <c>/app/api/desk/&lt;id&gt;/screen</c>).
/// The wire, the tiles, the pointer, the keys and the acknowledgements are the session on Matgate's own - the server's screen socket for
/// apps and the desk socket speak the same screen wire (Matgate's docs/thixdesk-plan.md) - so a desk session is that class plus the
/// handshake before the first picture: <c>desk.hello</c> to the other computer, its <c>desk.auth</c> (is a password needed?), the user's
/// <c>desk.password</c>, then the question at that computer, then <c>desk.accepted</c> or <c>desk.denied</c>. The types and names are
/// Matgate's (Mat.Remote.Contracts), the same ThixDesk uses.
/// <para>
/// <b>The modes</b> (step 10, the feature <c>viewmode</c> of the server): the hello names what the viewer wants - "view" (only watch) or "control" - the host and the server
/// hold the session to it and tell the mode that counts (<c>desk.accepted</c>, <c>desk.mode</c>). In "view" this class sends nothing that reaches the other computer (no
/// pointer, key, Strg+Alt+Entf, clipboard; <see cref="ViewOnly"/> is the list the host and the server hold to as well); <see cref="RequestControl"/> asks the person there,
/// whose answer comes as <c>desk.mode</c> (<see cref="DeskScreenCallbacks.ModeChanged"/>). A server without the feature knows only control: "view" is refused before connecting.
/// </para>
/// </summary>
public sealed partial class MatgateScreen
{
    /// <summary>What only a desk session has: the account, the computer, the session id of the handshake and the app's callbacks.</summary>
    private sealed record DeskMode(DeskAccount Account, string DeskId, string Title, string Session, DeskScreenCallbacks Callbacks, string WantedMode);

    private bool _askedBefore;
    private bool _modeAware;
    private string _mode = DeskModes.Control;
    private bool _controlAsked;

    private MatgateScreen(Uri uri, string token, DeskMode desk, IScreenHost host)
    {
        _uri = uri;
        _token = token;
        _desk = desk;
        _host = host;
    }

    /// <summary>Where the desk session is on its way to the picture (null: not a desk session).</summary>
    public DeskPhase? Phase { get; private set; }

    /// <summary>
    /// The mode the session is in: <see cref="DeskModes.View"/> (only watching: nothing is sent to the other computer) or <see cref="DeskModes.Control"/>;
    /// null: not a desk session. Before the other computer says yes it is what the connection asked for.
    /// </summary>
    public string? Mode => _desk is null ? null : _mode;

    /// <summary>The session watches and may ask for control: the server knows the modes and no request is waiting for its answer.</summary>
    public bool CanRequestControl => _desk is not null && _modeAware && _mode == DeskModes.View && !_controlAsked;

    /// <summary>A request for control waits for the answer of the person at the other computer.</summary>
    public bool ControlRequested => _controlAsked;

    /// <summary>
    /// "Steuerung anfordern": the person at the other computer is asked "&lt;Name&gt; möchte jetzt steuern - Zulassen / Ablehnen" and the answer comes as a mode
    /// (<see cref="DeskScreenCallbacks.ModeChanged"/>). False when there is nothing to ask for (already controlling, a request still waits, a server without modes).
    /// </summary>
    public bool RequestControl()
    {
        if (!CanRequestControl)
        {
            return false;
        }

        _controlAsked = true;
        Post(DeskOps.RequestControl, ToData(new DeskControlRequest(_desk!.Session)));
        return true;
    }

    /// <summary>The session of a <see cref="ConnectionProtocol.Desk"/> connection - its Desk-ID on its desk account - sized for the window.</summary>
    public static MatgateScreen ForDesk(RemoteConnection connection, int fitWidth, int fitHeight, IScreenHost host, DeskScreenCallbacks callbacks)
    {
        if (!connection.Protocol.IsDesk())
        {
            throw new BusinessException("Das ist keine Desk-Verbindung.");
        }

        if (DeskApi.ParseId(connection.Host) is not { } deskId)
        {
            throw new BusinessException("Die Desk-ID hat neun Ziffern (zum Beispiel 123 456 789).", nameof(RemoteConnection.Host));
        }

        var (account, token) = DeskServers.RequireSignedIn(connection.DeskAccountId, connection.DeskServerUrl);
        var session = "d" + Guid.NewGuid().ToString("N");
        var wanted = connection.DeskViewOnly ? DeskModes.View : DeskModes.Control;
        var desk = new DeskMode(account, deskId, connection.Name.Length > 0 ? connection.Name : DeskApi.FormatId(deskId), session, callbacks, wanted);
        return new MatgateScreen(DeskUri(account.ServerUrl, deskId, session, fitWidth, fitHeight), token, desk, host) { _mode = wanted };
    }

    internal static Uri DeskUri(string serverUrl, string deskId, string session, int fitWidth, int fitHeight)
    {
        var builder = new UriBuilder(serverUrl.TrimEnd('/') + DeskApi.ScreenPath(deskId))
        {
            Query = $"session={Uri.EscapeDataString(session)}&picture={DeskApi.PictureTiles}&fitWidth={Math.Max(0, fitWidth)}&fitHeight={Math.Max(0, fitHeight)}",
        };
        builder.Scheme = builder.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        return builder.Uri;
    }

    /// <summary>What a reason of <see cref="DeskDeniedReasons"/> means for the user.</summary>
    public static string DeniedText(string reason) => reason switch
    {
        DeskDeniedReasons.Password => "Das Kennwort war falsch. Nach drei Fehlversuchen sperrt der andere PC für 30 Sekunden.",
        DeskDeniedReasons.Declined => "Der Zugriff wurde am anderen PC abgelehnt.",
        DeskDeniedReasons.Busy => "Dieser PC wird gerade von jemand anderem gesteuert.",
        DeskDeniedReasons.Gone => "Der andere PC ist nicht mehr mit dem Server verbunden.",
        DeskDeniedReasons.Timeout => "Am anderen PC hat niemand geantwortet.",
        DeskDeniedReasons.ViewUnsupported => "Der andere PC kann „Nur ansehen“ nicht (ein älteres Programm). Du kannst ihn stattdessen steuern.",
        _ => "Der Zugriff wurde abgelehnt.",
    };

    /// <summary>What a reason of <see cref="DeskModeReasons"/> means for the viewer, in words (null: nothing to say, the session just began in that mode).</summary>
    public static string? ModeText(string reason) => reason switch
    {
        DeskModeReasons.Granted => "Steuerung erlaubt – du steuerst den PC jetzt.",
        DeskModeReasons.Revoked => "Die Person am anderen PC hat die Steuerung zurückgenommen – du siehst nur noch zu.",
        DeskModeReasons.Declined => "Die Person am anderen PC hat die Steuerung abgelehnt – du siehst weiter nur zu.",
        DeskModeReasons.Timeout => "Am anderen PC hat niemand auf die Anfrage zur Steuerung geantwortet – du siehst weiter nur zu.",
        DeskModeReasons.Unsupported => "Dieser PC kann nicht nach der Steuerung gefragt werden (ein älteres Programm) – du siehst weiter nur zu.",
        DeskModeReasons.NotAllowed => "Du darfst diesen PC nur ansehen.",
        _ => null,
    };

    // The socket to the server, with the refusals worded for a Desk-ID (a 401 means the server signed this computer out).
    private async Task<WebSocket> ConnectDeskAsync(CancellationToken cancellationToken)
    {
        var desk = _desk!;
        SetPhase(DeskPhase.Connecting);
        await FindOutModesAsync(cancellationToken);
        try
        {
            return await MatgateRelay.OpenSocketAsync(_uri, _token, cancellationToken);
        }
        catch (SocketRefusedException refused)
        {
            Log.Warning($"Desk session {desk.DeskId}: {(int)refused.Status} {refused.Message}");
            if (refused.Status == HttpStatusCode.Unauthorized)
            {
                DeskServers.MarkSignedOut(desk.Account.Id);
            }

            var id = DeskApi.FormatId(desk.DeskId);
            var server = desk.Account.Name;
            throw new BusinessException(refused.Status switch
            {
                HttpStatusCode.Unauthorized => $"Dieser Computer ist bei „{server}“ nicht mehr angemeldet – bitte neu anmelden (Desk › Anmelden).",
                HttpStatusCode.Forbidden => $"Du darfst den PC {id} auf „{server}“ nicht steuern.",
                HttpStatusCode.NotFound => $"Die ID {id} gibt es auf „{server}“ nicht (mehr). Ist der andere PC noch mit dem Server verbunden?",
                HttpStatusCode.BadGateway => $"„{server}“ erreicht den PC {id} gerade nicht.",
                HttpStatusCode.TooManyRequests => $"„{server}“ nimmt gerade keine weitere Verbindung an – bitte gleich noch einmal.",
                0 => $"„{server}“ ist unter {desk.Account.ServerUrl} nicht erreichbar.",
                _ => $"„{server}“ hat die Verbindung abgelehnt ({(int)refused.Status}).",
            });
        }
    }

    // Does the server know the modes? An account saved before ThixGate kept the features of a server is asked again - and "Nur ansehen" is refused on a server that does
    // not (it would let the viewer control, whatever this program sends).
    private async Task FindOutModesAsync(CancellationToken cancellationToken)
    {
        var desk = _desk!;
        var account = desk.Account;
        if (!account.CanViewOnly && desk.WantedMode == DeskModes.View)
        {
            var check = await DeskServers.RecheckAsync(account.Id, cancellationToken);
            if (check.Info is null)
            {
                throw new BusinessException(check.Message);
            }

            account = DeskServers.Find(account.Id) ?? account;
        }

        _modeAware = account.CanViewOnly;
        if (!_modeAware && desk.WantedMode == DeskModes.View)
        {
            throw new BusinessException($"„{account.Name}“ kennt „Nur ansehen“ nicht (es braucht einen MatGate-Server ab 0.71 oder ein MatDesk mit der Funktion). Bitte den Server aktualisieren oder die Verbindung auf „Steuern“ stellen.");
        }
    }

    private async Task StartDeskAsync()
    {
        SetPhase(DeskPhase.Greeting);
        // A server that knows the modes gets the wish (the host names it when it asks the person); an older one gets the hello it always got.
        await SendAsync(DeskOps.Hello, ToData(new DeskHello(_desk!.Session, Mode: _modeAware ? _desk.WantedMode : null)));
    }

    // What the server says when the other computer goes away or cannot share (its English words, Matgate's DeskRelay), in German; anything else stays as it is.
    internal static string DeskErrorText(string message) => message switch
    {
        "The connection to the host was lost." => DeniedText(DeskDeniedReasons.Gone),
        "This host does not share its screen." => "Der andere PC gibt seinen Bildschirm nicht frei.",
        "Cancelled." => "Die Verbindung wurde abgebrochen.",
        _ => message,
    };

    private string DeskEndedText() => $"„{_desk!.Account.Name}“ hat die Sitzung beendet.";

    private string DeskLostText() => $"Die Verbindung zu „{_desk!.Account.Name}“ ist abgerissen.";

    // The other computer says whether it wants the password, and later that the person there said yes. After a wrong password it asks again
    // (AttemptsLeft); it never says anything about the question to the person - that answer is desk.accepted or desk.denied.
    private void HandleDesk(string op, JsonObject data)
    {
        if (op == DeskOps.Accepted)
        {
            // The mode that counts: at most what was asked for (the host may give less, never more), whatever else arrives.
            if (_modeAware)
            {
                var given = DeskModes.Normalize(ScreenText(data, "mode") ?? _desk!.WantedMode);
                ChangeMode(_desk!.WantedMode == DeskModes.View ? DeskModes.View : given, DeskModeReasons.Start);
            }

            SetPhase(DeskPhase.Opening);
            return;
        }

        if (op == DeskOps.Mode)
        {
            HandleMode(data);
            return;
        }

        _ = AnswerAuthAsync(data);
    }

    // desk.mode: an answer to the request for control, the person at the other computer taking control back, or the mode the session begins in.
    private void HandleMode(JsonObject data)
    {
        if (!_modeAware)
        {
            return;
        }

        var reason = ScreenText(data, "reason") ?? DeskModeReasons.Start;
        var mode = DeskModes.Normalize(ScreenText(data, "mode"));

        // Control only ever comes as the answer "granted" (or as the start of a session that asked for it); anything else that says control is not believed.
        if (mode == DeskModes.Control && reason != DeskModeReasons.Granted && !(reason == DeskModeReasons.Start && _desk!.WantedMode == DeskModes.Control))
        {
            mode = DeskModes.View;
        }

        if (reason != DeskModeReasons.Start)
        {
            _controlAsked = false;
        }

        ChangeMode(mode, reason);
    }

    private void ChangeMode(string mode, string reason)
    {
        _mode = mode;
        if (mode == DeskModes.Control)
        {
            _controlAsked = false;
        }

        _desk?.Callbacks.ModeChanged?.Invoke(new DeskModeChange(mode, reason));
    }

    private async Task AnswerAuthAsync(JsonObject data)
    {
        var desk = _desk!;
        try
        {
            if (data["passwordRequired"] is not JsonValue { } required || !required.TryGetValue<bool>(out var needed) || !needed)
            {
                SetPhase(DeskPhase.WaitingForConfirmation);
                return;
            }

            var attemptsLeft = data["attemptsLeft"] is JsonValue left && left.TryGetValue<int>(out var number) ? number : (int?)null;
            var failed = _askedBefore;
            _askedBefore = true;
            SetPhase(DeskPhase.PasswordNeeded);

            // The question closes when the session ends (the server's deadline, the other computer going away, the line breaking, the
            // viewer closing): what is typed after that goes nowhere and moves nothing.
            using var asking = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
            _ = _ended.Task.ContinueWith(_ => CancelQuietly(asking), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            var password = await desk.Callbacks.AskPassword(new DeskPasswordPrompt(failed, attemptsLeft), asking.Token);
            if (_ended.Task.IsCompleted)
            {
                return;
            }

            if (password is null)
            {
                _ready.TrySetCanceled();
                _ended.TrySetResult(null);
                return;
            }

            SetPhase(DeskPhase.WaitingForConfirmation);
            await SendAsync(DeskOps.Password, ToData(new DeskPassword(desk.Session, password)));
        }
        catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException or JsonException)
        {
            _ready.TrySetCanceled();
        }
    }

    private static void CancelQuietly(CancellationTokenSource source)
    {
        try
        {
            source.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // desk.denied ends the session before there is a picture: what ConnectAsync throws, so the session view can say why.
    private string DeskDenied(JsonObject data)
    {
        var reason = ScreenText(data, "reason") ?? DeskDeniedReasons.Declined;
        _ready.TrySetException(new DeskDeniedException(reason, DeniedText(reason)));
        return DeniedText(reason);
    }

    private void SetPhase(DeskPhase phase)
    {
        if (_ended.Task.IsCompleted)
        {
            return;
        }

        Phase = phase;
        _desk?.Callbacks.PhaseChanged?.Invoke(phase);
    }

    private static JsonObject ToData<T>(T message) => JsonSerializer.SerializeToNode(message, DeskApi.Json)!.AsObject();
}
