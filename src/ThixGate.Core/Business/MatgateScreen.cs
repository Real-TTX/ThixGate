using System.Buffers.Binary;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mat.Remote.Contracts.Desk;
using Matgate.Display;
using ThixGate.Core.Infrastructure;
using ThixGate.Core.Models;

namespace ThixGate.Core.Business;

/// <summary>
/// "Sitzung auf Matgate" (Matgate's docs/thixgate-plan.md, stage 3): the remote desktop runs in Matgate - with Matgate's login, the one
/// only Matgate knows - and this backend shows it. It is an <see cref="IScreenBackend"/> like the engine's own RDP and VNC clients, so the
/// session window does not know the difference. The WebSocket (<c>/app/api/screen/&lt;connection&gt;</c>) speaks Matgate's screen
/// protocol (frames of a 4-byte header length, a JSON header and a payload); the picture comes as "screen.tiles" - pieces of the screen,
/// BGRX rows in zlib - each acknowledged, which paces Matgate. Keys and pointer go as "screen.input" in the engine's own form; for a
/// connection the user may only watch, Matgate passes nothing on. Sound as PCM on request (screen.audio), the picture quality can change while it runs (screen.config); the clipboard with text both ways (screen.clip.set / screen.clip; not while watching).
/// </summary>
public sealed partial class MatgateScreen : IScreenBackend, IScreenMeter
{
    /// <summary>The largest message accepted: a whole 4096 x 2304 screen that did not compress at all.</summary>
    private const int MaxMessageBytes = 48 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Uri _uri;
    private readonly string _token;
    private readonly MatgateAccount? _account;
    private readonly IScreenHost _host;
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<string?> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _frameGate = new();

    private WebSocket? _socket;
    private readonly DeskMode? _desk;
    private long _received;

    /// <summary>Bytes of Matgate's messages (the picture comes compressed).</summary>
    public long BytesReceived => Interlocked.Read(ref _received);

    /// <summary>The round trip to Matgate; the way on to the remote desktop is Matgate's.</summary>
    public TimeSpan? RoundTrip => MatgateRelay.RoundTripOf(_socket);

    /// <summary>How far the remote desktop is from Matgate, as Matgate last told (screen.stats hostRtt; null: not told).</summary>
    public TimeSpan? HostRoundTrip { get; private set; }
    private Task? _reading;
    private byte[]? _pixels;
    private int _width;
    private int _height;
    private int _colours;

    private MatgateScreen(Uri uri, string token, MatgateAccount account, IScreenHost host)
    {
        _uri = uri;
        _token = token;
        _account = account;
        _host = host;
    }

    /// <summary>The session of a connection "über Matgate" with <see cref="RemoteConnection.SessionOnMatgate"/>, sized for the window.</summary>
    public static MatgateScreen For(RemoteConnection connection, int fitWidth, int fitHeight, IScreenHost host)
    {
        AccessPolicy.EnsureMatgateAllowed();
        var account = (connection.MatgateAccountId is { } accountId ? MatgateService.Find(accountId) : null)
            ?? throw new BusinessException("Der MatGate-Server dieser Verbindung ist auf diesem Computer nicht eingerichtet (Gateway › Verbinden über).");
        var token = MatgateService.ReadToken(account)
            ?? throw new BusinessException($"Dieser Computer ist bei „{account.Name}“ nicht angemeldet (MatGate-Server › Anmelden).");
        if (connection.MatgateConnectionId is not { } matgateConnection)
        {
            throw new BusinessException("Bitte unter „Gateway“ die Verbindung auf dem MatGate-Server wählen.");
        }

        if (!connection.Protocol.IsScreen())
        {
            throw new BusinessException("Eine Sitzung auf dem MatGate-Server gibt es für Remote Desktop und VNC.");
        }

        return new MatgateScreen(ScreenUri(account.ServerUrl, matgateConnection, SessionTargets.QualityName(connection.Quality), connection.Resolution, fitWidth, fitHeight), token, account, host);
    }

    internal static Uri ScreenUri(string serverUrl, Guid connectionId, string quality, string resolution, int fitWidth, int fitHeight)
    {
        var builder = new UriBuilder(serverUrl.TrimEnd('/') + "/app/api/screen/" + connectionId.ToString("D"))
        {
            Query = $"quality={Uri.EscapeDataString(quality)}&resolution={Uri.EscapeDataString(resolution)}&fitWidth={Math.Max(0, fitWidth)}&fitHeight={Math.Max(0, fitHeight)}",
        };
        builder.Scheme = builder.Scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        return builder.Uri;
    }

    /// <summary>Only to watch: Matgate passes no key and no pointer on.</summary>
    public bool WatchOnly { get; private set; }

    public string Name => _desk?.Account.Name ?? _account!.Name;

    public bool ClipImages => false;

    public bool ClipFiles => false;

    /// <summary>Matgate sends the sound of the remote desktop as PCM (48 kHz, 16 bit, stereo) when asked to.</summary>
    public bool Sound => _desk is null;

    public int ColorDepth => _colours;

    public bool QualityColours => false;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        _socket = _desk is null ? await MatgateRelay.ConnectAsync(_uri, _token, _account!, cancellationToken) : await ConnectDeskAsync(cancellationToken);
        _reading = Task.Run(ReadAsync, CancellationToken.None);
        if (_desk is not null)
        {
            // The desk handshake starts with the viewer's hello; the other computer answers over the reading task.
            await StartDeskAsync();
        }

        using var registration = cancellationToken.Register(() => _ready.TrySetCanceled(cancellationToken));
        await _ready.Task;
    }

    public async Task<string?> RunAsync(CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(() => _ended.TrySetResult(null));
        var reason = await _ended.Task;
        if (cancellationToken.IsCancellationRequested)
        {
            await SendAsync("screen.close", [], default);
        }

        return reason;
    }

    public bool WithFrame(FrameReader reader)
    {
        lock (_frameGate)
        {
            if (_pixels is null)
            {
                return false;
            }

            reader(_pixels, _width * 4, _width, _height);
            return true;
        }
    }

    // Watching a desk session (mode "view"): nothing goes to the other computer - the host and the server would drop it, this is so that nothing is sent for nothing.
    private bool Watching => _desk is not null && _mode == DeskModes.View;

    public void Input(JsonObject data)
    {
        if (!Watching)
        {
            Post("screen.input", data);
        }
    }

    public void Resize(int width, int height)
    {
        // A desk session shows the other computer's screen as it is.
        if (_desk is null)
        {
            Post("screen.config", new JsonObject { ["fitWidth"] = width, ["fitHeight"] = height });
        }
    }

    public void Clip(string op, JsonObject data, ReadOnlyMemory<byte> payload)
    {
        // Text goes to the session as Matgate's web app sends it (Matgate lets screen.clip.* through unless the user may only watch).
        if (op == "screen.clip.set" && !WatchOnly && _desk is null)
        {
            _ = SendAsync(op, data, payload);
        }
    }

    public Task<ClipPiece> ClipReadAsync(string token, int index, long offset, CancellationToken cancellationToken) =>
        Task.FromException<ClipPiece>(new ScreenException("Die Zwischenablage einer Sitzung auf dem MatGate-Server gibt es noch nicht."));

    public void SecureAttention()
    {
        if (!Watching)
        {
            Post("screen.sas", []);
        }
    }

    public void SoundEnabled(bool on)
    {
        // Sound and clipboard of a desk session come later (Matgate's docs/thixdesk-plan.md, step 9.2).
        if (_desk is null)
        {
            Post("screen.audio", new JsonObject { ["on"] = on, ["codec"] = "pcm" });
        }
    }

    /// <summary>Another picture quality while the session runs ("auto", "medium", "low", "fast"): Matgate changes its encoder at once.</summary>
    public void Quality(string quality)
    {
        if (_desk is null)
        {
            Post("screen.config", new JsonObject { ["quality"] = quality });
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _ready.TrySetCanceled();
        _ended.TrySetResult(null);
        if (_socket is { } socket)
        {
            try
            {
                if (socket.State == WebSocketState.Open)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token);
                }
            }
            catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
            }

            if (_reading is { } reading)
            {
                await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(3)));
            }

            socket.Dispose();
        }
    }

    // ---- Matgate's messages ----

    private async Task ReadAsync()
    {
        string? reason = _desk is null ? "Der MatGate-Server hat die Sitzung beendet." : DeskEndedText();
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var message = await ReceiveAsync(_socket!, _stop.Token);
                if (message is null)
                {
                    break;
                }

                Interlocked.Add(ref _received, message.Value.Length);

                var (op, data, payload) = Decode(message.Value);
                if (op == "screen.ended")
                {
                    reason = ScreenText(data, "message");
                    if (reason is null && ScreenText(data, "reason") == "taken")
                    {
                        reason = "Die Sitzung wird jetzt an anderer Stelle angezeigt.";
                    }

                    break;
                }

                if (_desk is not null && op == DeskOps.Denied)
                {
                    reason = DeskDenied(data);
                    break;
                }

                if (op == "screen.error")
                {
                    reason = ScreenText(data, "message") ?? "Der MatGate-Server konnte die Sitzung nicht öffnen.";
                    if (_desk is not null)
                    {
                        reason = DeskErrorText(reason);
                    }

                    _ready.TrySetException(new ScreenException(reason));
                    break;
                }

                Handle(op, data, payload);
            }
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or InvalidDataException or JsonException or ObjectDisposedException)
        {
            if (!_stop.IsCancellationRequested)
            {
                Log.Warning($"Session on Matgate {_account?.Id ?? _desk?.Account.Id}: {exception.GetType().Name}: {exception.Message}");
                reason = _desk is null ? "Die Verbindung zum MatGate-Server ist abgerissen." : DeskLostText();
            }
        }

        _ready.TrySetException(new ScreenException(reason ?? "Der MatGate-Server hat die Sitzung beendet."));
        _ended.TrySetResult(reason);
    }

    private void Handle(string op, JsonObject data, ReadOnlyMemory<byte> payload)
    {
        switch (op)
        {
            case DeskOps.Auth or DeskOps.Accepted or DeskOps.Mode when _desk is not null:
                HandleDesk(op, data);
                break;
            case "screen.ready":
                WatchOnly = data["watchOnly"]?.GetValue<bool>() == true;
                _colours = Number(data, "colours");
                if (_desk is not null)
                {
                    SetPhase(DeskPhase.Open);
                }

                lock (_frameGate)
                {
                    Allocate(Number(data, "width"), Number(data, "height"));
                }

                if (WatchOnly)
                {
                    _host.Status("watch-only", "Nur ansehen");
                }

                _ready.TrySetResult();
                break;
            case "screen.monitor":
                lock (_frameGate)
                {
                    Allocate(Number(data, "width"), Number(data, "height"));
                }

                break;
            case ScreenTiles.Op:
                if (Tile(data, payload) is { } changed)
                {
                    _host.Dirty(changed.X, changed.Y, changed.Width, changed.Height);
                }

                Post("screen.ack", new JsonObject { ["seq"] = data["seq"]?.GetValue<long>() ?? 0 });
                break;
            case "screen.cursor":
                if (ScreenText(data, "format") == "rgba")
                {
                    var (width, height) = (Number(data, "width"), Number(data, "height"));
                    if (width > 0 && height > 0 && payload.Length >= width * height * 4)
                    {
                        _host.Cursor(Number(data, "x"), Number(data, "y"), width, height, payload.Span[..(width * height * 4)]);
                    }
                }
                else
                {
                    _host.CursorDefault();
                }

                break;
            case "screen.pointer":
                _host.CursorHidden(data["visible"]?.GetValue<bool>() == false);
                break;
            case "screen.audio":
                if (payload.Length >= 4)
                {
                    _host.Audio(payload.Span, 48000, 2);
                }

                break;
            case "screen.stats":
                HostRoundTrip = data["hostRtt"] is System.Text.Json.Nodes.JsonValue host && host.TryGetValue<double>(out var milliseconds) ? TimeSpan.FromMilliseconds(milliseconds) : null;
                break;
            case "screen.clip":
                // Copied on the remote desktop: text (and a picture) reach this computer's clipboard; files would need Matgate's download.
                if (ScreenText(data, "kind") is "text" or "image")
                {
                    _host.Event(op, data, payload);
                }

                break;
            case "screen.status":
                _host.Status(ScreenText(data, "state") ?? "", ScreenText(data, "message"));
                break;
            case "screen.auth":
                _ = AnswerAsync(data);
                break;
        }
    }

    // Matgate asks for what is missing to sign in; the answer goes to Matgate (which signs in), never into ThixGate's vault.
    private async Task AnswerAsync(JsonObject data)
    {
        try
        {
            var need = data["need"] is JsonArray fields ? fields.Select(field => field?.GetValue<string>() ?? "").Where(field => field.Length > 0).ToArray() : [];
            var answer = await _host.AskAsync(need, ScreenText(data, "username") ?? "", ScreenText(data, "domain") ?? "", data["failed"]?.GetValue<bool>() == true, _stop.Token);
            await SendAsync("screen.auth", answer is null
                ? new JsonObject { ["cancel"] = true }
                : new JsonObject { ["username"] = answer.UserName, ["password"] = answer.Password, ["domain"] = answer.Domain });
        }
        catch (Exception exception) when (exception is OperationCanceledException or InvalidOperationException or FormatException)
        {
        }
    }

    // A piece of the screen into the picture; returns where it went.
    private (int X, int Y, int Width, int Height)? Tile(JsonObject data, ReadOnlyMemory<byte> payload)
    {
        if (ScreenText(data, "format") != ScreenTiles.Format)
        {
            return null;
        }

        var (x, y, width, height) = (Number(data, "x"), Number(data, "y"), Number(data, "width"), Number(data, "height"));
        var (screenWidth, screenHeight) = (Number(data, "screenWidth"), Number(data, "screenHeight"));
        lock (_frameGate)
        {
            if (screenWidth != _width || screenHeight != _height)
            {
                Allocate(screenWidth, screenHeight);
            }

            if (_pixels is null || width <= 0 || height <= 0 || x < 0 || y < 0 || x + width > _width || y + height > _height)
            {
                return null;
            }

            // The one class that packs the tiles (Mat.Remote.Contracts) unpacks them: the host, the server's session for apps and this viewer cannot drift apart.
            byte[] rows;
            try
            {
                rows = ScreenTiles.Unpack(payload.Span, width, height);
            }
            catch (InvalidDataException exception)
            {
                Log.Warning($"Session on Matgate: a tile was dropped: {exception.Message}");
                return null;
            }

            var row = width * 4;
            for (var line = 0; line < height; line++)
            {
                rows.AsSpan(line * row, row).CopyTo(_pixels.AsSpan((y + line) * _width * 4 + x * 4, row));
            }
        }

        return (x, y, width, height);
    }

    private void Allocate(int width, int height)
    {
        if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || (width == _width && height == _height && _pixels is not null))
        {
            return;
        }

        _pixels = new byte[width * height * 4];
        _width = width;
        _height = height;
    }

    private void Post(string op, JsonObject data) => _ = SendAsync(op, data, default);

    private async Task SendAsync(string op, JsonObject data, ReadOnlyMemory<byte> payload = default)
    {
        if (_socket is not { State: WebSocketState.Open } socket)
        {
            return;
        }

        var message = Encode(op, data, payload.Span);
        try
        {
            await _sending.WaitAsync(_stop.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            await socket.SendAsync(message, WebSocketMessageType.Binary, endOfMessage: true, _stop.Token);
        }
        catch (Exception exception) when (exception is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
        }
        finally
        {
            _sending.Release();
        }
    }

    // ---- the wire (Matgate's AgentWire) ----

    internal static byte[] Encode(string op, JsonObject data, ReadOnlySpan<byte> payload = default)
    {
        var header = JsonSerializer.SerializeToUtf8Bytes(new JsonObject { ["kind"] = "evt", ["op"] = op, ["data"] = data }, Json);
        var message = new byte[4 + header.Length + payload.Length];
        BinaryPrimitives.WriteInt32BigEndian(message, header.Length);
        header.CopyTo(message, 4);
        payload.CopyTo(message.AsSpan(4 + header.Length));
        return message;
    }

    internal static (string Op, JsonObject Data, ReadOnlyMemory<byte> Payload) Decode(ReadOnlyMemory<byte> message)
    {
        if (message.Length < 4)
        {
            throw new InvalidDataException("Message too short.");
        }

        var headerLength = BinaryPrimitives.ReadInt32BigEndian(message.Span);
        if (headerLength < 2 || headerLength > message.Length - 4)
        {
            throw new InvalidDataException("Invalid header length.");
        }

        var header = JsonNode.Parse(message.Span.Slice(4, headerLength)) as JsonObject ?? throw new InvalidDataException("No header.");
        var data = header["data"] as JsonObject ?? [];
        header.Remove("data");
        return (header["op"]?.GetValue<string>() ?? "", data, message[(4 + headerLength)..]);
    }

    private static async Task<ReadOnlyMemory<byte>?> ReceiveAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            message.Write(buffer, 0, result.Count);
            if (message.Length > MaxMessageBytes)
            {
                throw new InvalidDataException("Message too large.");
            }

            if (result.EndOfMessage)
            {
                return message.GetBuffer().AsMemory(0, (int)message.Length);
            }
        }
    }

    private static int Number(JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue<double>(out var number) && double.IsFinite(number) ? (int)Math.Clamp(number, int.MinValue, int.MaxValue) : 0;

    private static string? ScreenText(JsonObject data, string name) =>
        data[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
