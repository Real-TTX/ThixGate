using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Mat.Remote.Contracts.Desk;
using ThixGate.Core.Business;
using ThixGate.Core.Infrastructure;
using ThixGate.Core.Models;

namespace ThixGate.Tests;

/// <summary>
/// The connection type "Desk" (Desk-ID @ Konto; Matgate's docs/thixdesk-plan.md, step 9.4): ThixGate against a desk server (Desk-API v1) as a
/// fake - finding a server (<c>/app/api/desk/info</c>), the sign-in in the browser with PKCE and <c>client_id=thixdesk</c>, the connection in the
/// library, and the screen socket with its handshake (<c>desk.hello</c>, <c>desk.auth</c>, <c>desk.password</c>, <c>desk.accepted</c>, <c>desk.denied</c>) - the
/// fake plays the server and the other computer.
/// </summary>
public sealed partial class DeskTests
{
    private const string Server = "https://matgate.test";

    /// <summary>A desk server as far as ThixGate speaks to it over HTTP: info (anonymous), the sign-in, logout.</summary>
    private sealed class FakeDeskServer : HttpMessageHandler
    {
        public const string Token = "mgd_test-token";
        public static readonly Guid DeviceId = Guid.Parse("0d000000-0000-4000-8000-000000000002");

        public string? Challenge { get; set; }

        public string Code { get; } = "one-time-code";

        public DeskInfo? Info { get; set; } = new(1, DeskApi.KindMatgate, "Matgate Labor", "0.66.0", true, DeskApi.Features);

        public string? InfoText { get; set; }

        public bool Unreachable { get; set; }

        public int LogoutCalls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Unreachable)
            {
                throw new HttpRequestException("no route to host");
            }

            var path = request.RequestUri!.AbsolutePath;
            if (path == DeskApi.InfoPath)
            {
                if (InfoText is { } text)
                {
                    return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/html") };
                }

                return Info is { } info ? Json(info) : new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (path == "/app/api/token")
            {
                var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken)).RootElement;
                var verifier = body.GetProperty("codeVerifier").GetString()!;
                var computed = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                if (body.GetProperty("code").GetString() != Code || computed != Challenge || !body.GetProperty("redirectUri").GetString()!.StartsWith("http://127.0.0.1:", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
                }

                return Json(new { token = Token, deviceId = DeviceId, user = new { userName = "anna", displayName = "Anna Schmidt" } });
            }

            if (request.Headers.Authorization?.Parameter != Token)
            {
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }

            if (path == "/app/api/logout")
            {
                LogoutCalls++;
                return new HttpResponseMessage(HttpStatusCode.NoContent);
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T value) => new(HttpStatusCode.OK) { Content = JsonContent.Create(value, options: DeskApi.Json) };
    }

    /// <summary>The server end of the screen socket: ThixGate's connection becomes a WebSocket pair whose other end the test drives.</summary>
    private sealed class FakeScreenServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource<WebSocket> _far = new();

        public Uri? Asked { get; private set; }

        public string? Token { get; private set; }

        /// <summary>Set: ThixGate's connect fails as if the server answered with this status.</summary>
        public HttpStatusCode? Refuse { get; set; }

        public static FakeScreenServer Install()
        {
            var server = new FakeScreenServer();
            server._listener.Start();
            MatgateRelay.ConnectForTests = server.ConnectAsync;
            return server;
        }

        public Task<WebSocket> Far => _far.Task.WaitAsync(TimeSpan.FromSeconds(10));

        private async Task<WebSocket> ConnectAsync(Uri uri, string token, CancellationToken cancellationToken)
        {
            Asked = uri;
            Token = token;
            if (Refuse is { } status)
            {
                throw new SocketRefusedException(status, "refused");
            }

            var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)_listener.LocalEndpoint).Port, cancellationToken);
            var far = await _listener.AcceptTcpClientAsync(cancellationToken);
            _far.TrySetResult(WebSocket.CreateFromStream(far.GetStream(), isServer: true, subProtocol: null, keepAliveInterval: TimeSpan.Zero));
            return WebSocket.CreateFromStream(client.GetStream(), isServer: false, subProtocol: null, keepAliveInterval: TimeSpan.Zero);
        }

        public static Task Send(WebSocket socket, string op, JsonObject data, byte[]? payload = null) =>
            socket.SendAsync(MatgateScreen.Encode(op, data, payload), WebSocketMessageType.Binary, true, CancellationToken.None);

        public static async Task<(string Op, JsonObject Data)> Receive(WebSocket socket)
        {
            var buffer = new byte[64 * 1024];
            var result = await socket.ReceiveAsync(buffer, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
            var (op, data, _) = MatgateScreen.Decode(buffer.AsMemory(0, result.Count));
            return (op, data);
        }

        public void Dispose()
        {
            MatgateRelay.ConnectForTests = null;
            _listener.Stop();
        }
    }

    private static DeskAccount Add(FakeDeskServer? server = null, string name = "Support")
    {
        if (server is not null)
        {
            DeskServers.HandlerForTests = () => server;
        }

        return DeskServers.SaveAsync(new DeskAccount { Name = name, ServerUrl = Server }).GetAwaiter().GetResult();
    }

    // The browser: reads the question's address, "allows" and goes back to ThixGate's address on this computer.
    private static Action<string> Browser(FakeDeskServer server, Func<IReadOnlyDictionary<string, string>, string>? answer = null) => url =>
    {
        var query = LoopbackCallback.ParseQuery(new Uri(url).Query.TrimStart('?'));
        Assert.Equal("thixdesk", query["client_id"]);
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.Equal(AppInfo.MachineName, query["device"]);
        Assert.StartsWith(Server + "/app/authorize?", url, StringComparison.Ordinal);
        server.Challenge = query["code_challenge"];
        var back = query["redirect_uri"] + "?" + (answer?.Invoke(query) ?? $"code={server.Code}&state={Uri.EscapeDataString(query["state"])}");
        _ = Task.Run(async () =>
        {
            using var http = new HttpClient();
            var page = await http.GetStringAsync(back);
            Assert.Contains("Fertig", page, StringComparison.Ordinal);
        });
    };

    private static async Task<DeskAccount> SignedInAsync(FakeDeskServer fake)
    {
        var account = Add(fake);
        return await DeskServers.SignInAsync(account.Id, Browser(fake));
    }

    private static RemoteConnection DeskConnection(DeskAccount account, string id = "482 915 307", string name = "MUELLER-PC") =>
        LibraryService.SaveConnection(new RemoteConnection { Name = name, Protocol = ConnectionProtocol.Desk, Host = id, DeskAccountId = account.Id });

    // ---- finding a server ----

    [Fact]
    public async Task AServerThatSpeaksTheDeskApiBecomesAnAccountWithItsOwnNameAndKind()
    {
        using var data = new TestData();
        var fake = new FakeDeskServer { Info = new DeskInfo(1, DeskApi.KindMatDesk, "MatDesk Büro", "0.1.0", true, DeskApi.Features) };
        DeskServers.HandlerForTests = () => fake;

        var account = await DeskServers.SaveAsync(new DeskAccount { ServerUrl = "matgate.test/" });

        Assert.Equal((Server, "MatDesk Büro", DeskApi.KindMatDesk, "0.1.0"), (account.ServerUrl, account.Name, account.Kind, account.Version));
        Assert.NotNull(account.LastChecked);
        Assert.Equal(account.Id, Assert.Single(DeskServers.Accounts()).Id);
        Assert.Equal("MatDesk", DeskServers.DisplayKind(account.Kind));

        // A name of the user's own stays; the desk servers are not the Matgate accounts.
        var second = await DeskServers.SaveAsync(new DeskAccount { Name = "Labor", ServerUrl = "https://zwei.test" });
        Assert.Equal("Labor", second.Name);
        Assert.Empty(MatgateService.Accounts());
        DeskServers.Delete(second.Id);
        Assert.Single(DeskServers.Accounts());
    }

    [Fact]
    public async Task AServerWithoutApiOneIsRefusedWithAMessageThatSaysWhy()
    {
        using var data = new TestData();
        var fake = new FakeDeskServer { Info = new DeskInfo(0, DeskApi.KindMatgate, "Alt", "0.50.0", false, []) };
        DeskServers.HandlerForTests = () => fake;

        var tooOld = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SaveAsync(new DeskAccount { ServerUrl = Server }));
        Assert.Equal(nameof(DeskAccount.ServerUrl), tooOld.Field);
        Assert.Contains("Desk-API 0", tooOld.Message, StringComparison.Ordinal);

        fake.Info = null;
        var unknown = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SaveAsync(new DeskAccount { ServerUrl = Server }));
        Assert.Contains("antwortet kein Desk-Server", unknown.Message, StringComparison.Ordinal);

        fake.InfoText = "<html>Willkommen</html>";
        var web = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SaveAsync(new DeskAccount { ServerUrl = Server }));
        Assert.Contains("antwortet kein Desk-Server", web.Message, StringComparison.Ordinal);

        fake.Unreachable = true;
        var gone = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SaveAsync(new DeskAccount { ServerUrl = Server }));
        Assert.Contains("nicht erreichbar", gone.Message, StringComparison.Ordinal);
        Assert.Empty(DeskServers.Accounts());
    }

    [Fact]
    public async Task TheAddressIsNormalisedAndOnlyHttpsOrThisComputerCounts()
    {
        using var data = new TestData();
        Assert.Equal("https://desk.example.com", DeskServers.NormalizeServerUrl(" desk.example.com/ "));
        Assert.Equal("http://127.0.0.1:7093", DeskServers.NormalizeServerUrl("http://127.0.0.1:7093"));
        Assert.Throws<BusinessException>(() => DeskServers.NormalizeServerUrl("http://desk.example.com"));
        Assert.Throws<BusinessException>(() => DeskServers.NormalizeServerUrl("   "));

        Add(new FakeDeskServer());
        var twice = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SaveAsync(new DeskAccount { ServerUrl = "MATGATE.test" }));
        Assert.Contains("schon eingerichtet", twice.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APolicyThatLocksTheConfigurationOrDisablesMatgateStopsChanges()
    {
        using var data = new TestData();
        DeskServers.HandlerForTests = () => new FakeDeskServer();
        AccessPolicy.UsePolicyReaderForTests(name => name == "DisableMatgate");
        await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SaveAsync(new DeskAccount { ServerUrl = Server }));
        AccessPolicy.UsePolicyReaderForTests(name => name == "LockConfiguration");
        await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SaveAsync(new DeskAccount { ServerUrl = Server }));
    }

    // ---- sign-in ----

    [Fact]
    public async Task SignInGoesThroughTheBrowserAsThixDeskAndKeepsTheTokenProtected()
    {
        using var data = new TestData();
        var fake = new FakeDeskServer();
        var account = Add(fake);

        var signedIn = await DeskServers.SignInAsync(account.Id, Browser(fake));

        Assert.True(signedIn.IsSignedIn);
        Assert.Equal((FakeDeskServer.DeviceId, "anna", "Anna Schmidt"), (signedIn.DeviceId!.Value, signedIn.UserName, signedIn.DisplayName));
        Assert.Equal(FakeDeskServer.Token, DeskServers.ReadToken(signedIn));
        Assert.DoesNotContain(FakeDeskServer.Token, File.ReadAllText(AppPaths.SettingsFile));

        await DeskServers.SignOutAsync(account.Id);
        Assert.Equal(1, fake.LogoutCalls);
        Assert.False(DeskServers.Find(account.Id)!.IsSignedIn);
        Assert.Null(DeskServers.ReadToken(DeskServers.Find(account.Id)!));
    }

    [Fact]
    public async Task ACancelledOrForeignAnswerSignsNobodyIn()
    {
        using var data = new TestData();
        var fake = new FakeDeskServer();
        var account = Add(fake);

        var denied = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SignInAsync(account.Id,
            Browser(fake, query => $"error=access_denied&state={Uri.EscapeDataString(query["state"])}")));
        Assert.Contains("abgebrochen", denied.Message, StringComparison.Ordinal);

        var foreign = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SignInAsync(account.Id,
            Browser(fake, _ => $"code={fake.Code}&state=someone-elses")));
        Assert.Contains("passt nicht", foreign.Message, StringComparison.Ordinal);

        var wrongCode = await Assert.ThrowsAsync<BusinessException>(() => DeskServers.SignInAsync(account.Id,
            Browser(fake, query => $"code=not-the-code&state={Uri.EscapeDataString(query["state"])}")));
        Assert.Contains("nicht angenommen", wrongCode.Message, StringComparison.Ordinal);
        Assert.False(DeskServers.Find(account.Id)!.IsSignedIn);
    }

    [Fact]
    public async Task AnotherAddressEndsTheSignIn()
    {
        using var data = new TestData();
        var fake = new FakeDeskServer();
        var account = Add(fake);
        await DeskServers.SignInAsync(account.Id, Browser(fake));

        var moved = await DeskServers.SaveAsync(DeskServers.Find(account.Id)! with { ServerUrl = "https://anderswo.test" });

        Assert.False(moved.IsSignedIn);
        Assert.Null(DeskServers.ReadToken(moved));
    }

    // ---- the connection ----

    [Fact]
    public async Task ADeskConnectionIsADeskIdOnAnAccountWithoutLoginPortOrGateway()
    {
        using var data = new TestData();
        var account = Add(new FakeDeskServer());

        var saved = LibraryService.SaveConnection(new RemoteConnection
        {
            Name = "Kasse", Protocol = ConnectionProtocol.Desk, Host = " 482-915-307 ", Port = 3389, UserName = "x", Domain = "y", DeskAccountId = account.Id,
            Via = ConnectVia.Matgate, SessionOnMatgate = true,
        });

        Assert.Equal(("482915307", 0, "", "", ConnectVia.Direct, false), (saved.Host, saved.Port, saved.UserName, saved.Domain, saved.Via, saved.SessionOnMatgate));
        Assert.Equal(account.Id, saved.DeskAccountId);
        Assert.True(saved.Protocol.IsScreen());
        Assert.True(saved.Protocol.IsDesk());

        // Without nine digits or without an account of this computer it is no connection.
        var badId = Assert.Throws<BusinessException>(() => LibraryService.SaveConnection(saved with { Host = "48291530" }));
        Assert.Equal("DeskId", badId.Field);
        var noAccount = Assert.Throws<BusinessException>(() => LibraryService.SaveConnection(saved with { DeskAccountId = null, DeskServerUrl = "" }));
        Assert.Equal(nameof(RemoteConnection.DeskAccountId), noAccount.Field);
        Assert.Throws<BusinessException>(() => LibraryService.SaveConnection(saved with { DeskAccountId = Guid.NewGuid(), DeskServerUrl = "https://other.test" }));

        // Another protocol keeps no desk account.
        var rdp = LibraryService.SaveConnection(saved with { Id = Guid.NewGuid(), Protocol = ConnectionProtocol.Rdp, Host = "pc.lab" });
        Assert.Null(rdp.DeskAccountId);
    }

    [Fact]
    public async Task ADeskConnectionOfAnotherComputerIsNotImportedWithoutItsAccount()
    {
        using var data = new TestData();
        var account = Add(new FakeDeskServer());
        var own = DeskConnection(account);
        var path = Path.Combine(data.Folder, "export.thixgate.json");
        TransferService.Export(path);
        LibraryService.DeleteConnection(own.Id);

        var result = TransferService.Import(path);
        Assert.Equal(1, result.Connections);

        // The same file on a computer that does not know the account.
        LibraryService.DeleteConnection(own.Id);
        DeskServers.Delete(account.Id);
        var other = TransferService.Import(path);
        Assert.Equal((0, 1), (other.Connections, other.Skipped));
    }

    // ---- the screen socket ----

    private static (DeskScreenCallbacks Callbacks, List<DeskPhase> Phases, List<DeskPasswordPrompt> Prompts) Callbacks(Func<DeskPasswordPrompt, string?> password)
    {
        var phases = new List<DeskPhase>();
        var prompts = new List<DeskPasswordPrompt>();
        var callbacks = new DeskScreenCallbacks
        {
            AskPassword = (prompt, _) =>
            {
                prompts.Add(prompt);
                return Task.FromResult(password(prompt));
            },
            PhaseChanged = phase => phases.Add(phase),
        };
        return (callbacks, phases, prompts);
    }

    private static async Task<(string, long)> AckAsync(WebSocket far)
    {
        var message = await FakeScreenServer.Receive(far);
        return (message.Op, message.Data["seq"]!.GetValue<long>());
    }

    [Fact]
    public async Task TheScreenAsksTheHostForItsPasswordThenForTheAnswerOfThePersonAndShowsTheTiles()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = DeskConnection(account);
        using var screenServer = FakeScreenServer.Install();
        var (callbacks, phases, prompts) = Callbacks(prompt => prompt.Failed ? "xk7p2q" : "falsch");
        var host = new RecordingHost();

        await using var screen = (MatgateScreen)await SessionTargets.BackendAsync(connection, SessionTargets.LoginOf(connection), 1280, 720, host, CancellationToken.None, desk: callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await screenServer.Far;

        // The address: the desk id, a session, the picture "tiles".
        var asked = screenServer.Asked!;
        Assert.Equal("wss://matgate.test/app/api/desk/482915307/screen", asked.GetLeftPart(UriPartial.Path));
        var query = LoopbackCallback.ParseQuery(asked.Query.TrimStart('?'));
        Assert.Equal("tiles", query["picture"]);
        Assert.StartsWith("d", query["session"], StringComparison.Ordinal);
        Assert.Equal(("1280", "720"), (query["fitWidth"], query["fitHeight"]));
        Assert.Equal(FakeDeskServer.Token, screenServer.Token);
        Assert.Equal("Support", screen.Name);

        // The viewer starts: desk.hello with the session.
        var hello = await FakeScreenServer.Receive(far);
        Assert.Equal(DeskOps.Hello, hello.Op);
        Assert.Equal(query["session"], hello.Data["session"]!.GetValue<string>());

        // The host wants a password: a wrong one first, the host says so (two tries left), the right one follows.
        await FakeScreenServer.Send(far, DeskOps.Auth, new() { ["session"] = query["session"], ["passwordRequired"] = true });
        var first = await FakeScreenServer.Receive(far);
        Assert.Equal((DeskOps.Password, "falsch"), (first.Op, first.Data["password"]!.GetValue<string>()));
        await FakeScreenServer.Send(far, DeskOps.Auth, new() { ["session"] = query["session"], ["passwordRequired"] = true, ["attemptsLeft"] = 2 });
        var second = await FakeScreenServer.Receive(far);
        Assert.Equal((DeskOps.Password, "xk7p2q"), (second.Op, second.Data["password"]!.GetValue<string>()));
        Assert.Equal([false, true], prompts.Select(prompt => prompt.Failed));
        Assert.Equal(2, prompts[1].AttemptsLeft);

        // The person at the host says yes; the screen opens.
        await FakeScreenServer.Send(far, DeskOps.Accepted, new() { ["session"] = query["session"] });
        await FakeScreenServer.Send(far, "screen.ready", new() { ["width"] = 4, ["height"] = 2 });
        await connecting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(DeskPhase.Open, screen.Phase);
        Assert.Equal(
            [DeskPhase.Connecting, DeskPhase.Greeting, DeskPhase.PasswordNeeded, DeskPhase.WaitingForConfirmation, DeskPhase.PasswordNeeded, DeskPhase.WaitingForConfirmation, DeskPhase.Opening, DeskPhase.Open],
            phases);

        // A piece of the screen: 2 x 1 pixels at (1, 1), packed by the one class that packs them.
        var pixels = new byte[] { 1, 2, 3, 0, 4, 5, 6, 0 };
        var packed = ScreenTiles.Pack(pixels, 8, 0, 0, 2, 1);
        await FakeScreenServer.Send(far, ScreenTiles.Op, new() { ["seq"] = 7, ["format"] = ScreenTiles.Format, ["x"] = 1, ["y"] = 1, ["width"] = 2, ["height"] = 1, ["screenWidth"] = 4, ["screenHeight"] = 2 }, packed);
        Assert.Equal(("screen.ack", 7L), await AckAsync(far));
        Assert.Equal((1, 1, 2, 1), host.Dirty.Single());
        byte[]? frame = null;
        Assert.True(screen.WithFrame((bgrx, stride, width, height) => frame = bgrx.Slice(stride + 4, 8).ToArray()));
        Assert.Equal(pixels, frame);
        Assert.True(screen.BytesReceived > 0);

        // A tile that does not hold what it says is dropped, not drawn.
        await FakeScreenServer.Send(far, ScreenTiles.Op, new() { ["seq"] = 8, ["format"] = ScreenTiles.Format, ["x"] = 0, ["y"] = 0, ["width"] = 2, ["height"] = 1, ["screenWidth"] = 4, ["screenHeight"] = 2 }, [1, 2, 3]);
        Assert.Equal(("screen.ack", 8L), await AckAsync(far));
        Assert.Single(host.Dirty);

        // Mouse and keys go as screen.input, Strg+Alt+Entf as screen.sas; a desk session neither plays sound nor changes size or quality.
        screen.Input(new() { ["t"] = "k", ["s"] = 30 });
        var input = await FakeScreenServer.Receive(far);
        Assert.Equal(("screen.input", 30), (input.Op, input.Data["s"]!.GetValue<int>()));
        screen.SecureAttention();
        Assert.Equal("screen.sas", (await FakeScreenServer.Receive(far)).Op);
        Assert.False(screen.Sound);
        screen.SoundEnabled(true);
        screen.Resize(800, 600);
        screen.Quality("fast");
        screen.SecureAttention();
        Assert.Equal("screen.sas", (await FakeScreenServer.Receive(far)).Op);

        var running = screen.RunAsync(CancellationToken.None);
        await FakeScreenServer.Send(far, "screen.ended", new() { ["message"] = "Der andere PC hat die Sitzung beendet." });
        Assert.Equal("Der andere PC hat die Sitzung beendet.", await running.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task WithoutAPasswordTheViewerWaitsForTheAnswerOfThePerson()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = DeskConnection(account);
        using var screenServer = FakeScreenServer.Install();
        var (callbacks, phases, prompts) = Callbacks(_ => throw new InvalidOperationException("no password was asked for"));

        await using var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await screenServer.Far;
        await FakeScreenServer.Receive(far);

        // An invitation of this very supporter: no password, but the question at the host stays.
        await FakeScreenServer.Send(far, DeskOps.Auth, new() { ["passwordRequired"] = false });
        for (var until = DateTime.UtcNow.AddSeconds(5); phases.Last() != DeskPhase.WaitingForConfirmation && DateTime.UtcNow < until;)
        {
            await Task.Delay(10);
        }

        Assert.Equal(DeskPhase.WaitingForConfirmation, phases.Last());
        Assert.Empty(prompts);
        await FakeScreenServer.Send(far, DeskOps.Accepted, new());
        await FakeScreenServer.Send(far, "screen.ready", new() { ["width"] = 2, ["height"] = 2 });
        await connecting.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(DeskPhase.Open, screen.Phase);
    }

    [Theory]
    [InlineData(DeskDeniedReasons.Declined, "abgelehnt")]
    [InlineData(DeskDeniedReasons.Password, "Kennwort war falsch")]
    [InlineData(DeskDeniedReasons.Busy, "gerade von jemand anderem")]
    [InlineData(DeskDeniedReasons.Gone, "nicht mehr mit dem Server verbunden")]
    [InlineData(DeskDeniedReasons.Timeout, "niemand geantwortet")]
    public async Task ARefusalOfTheHostBecomesTheExceptionWithItsReason(string reason, string words)
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = DeskConnection(account);
        using var screenServer = FakeScreenServer.Install();
        var (callbacks, _, _) = Callbacks(_ => "x");

        await using var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await screenServer.Far;
        await FakeScreenServer.Receive(far);
        await FakeScreenServer.Send(far, DeskOps.Denied, new() { ["reason"] = reason });

        var denied = await Assert.ThrowsAsync<DeskDeniedException>(() => connecting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(reason, denied.Reason);
        Assert.Equal(reason == DeskDeniedReasons.Declined, denied.IsDeclined);
        Assert.Contains(words, denied.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WhenTheSessionEndsWhileThePasswordIsAskedTheQuestionIsCancelledAndAnAnswerAfterwardsChangesNothing()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = DeskConnection(account);
        using var screenServer = FakeScreenServer.Install();
        var phases = new List<DeskPhase>();
        var asking = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var typed = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callbacks = new DeskScreenCallbacks
        {
            AskPassword = (_, token) =>
            {
                asking.TrySetResult(token);
                return typed.Task;
            },
            PhaseChanged = phase => phases.Add(phase),
        };

        await using var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await screenServer.Far;
        await FakeScreenServer.Receive(far);
        await FakeScreenServer.Send(far, DeskOps.Auth, new() { ["passwordRequired"] = true });
        var token = await asking.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(token.IsCancellationRequested);

        // The server's deadline: the question goes away with the session.
        await FakeScreenServer.Send(far, DeskOps.Denied, new() { ["reason"] = DeskDeniedReasons.Timeout });
        await Assert.ThrowsAsync<DeskDeniedException>(() => connecting.WaitAsync(TimeSpan.FromSeconds(5)));
        for (var until = DateTime.UtcNow.AddSeconds(5); !token.IsCancellationRequested && DateTime.UtcNow < until;)
        {
            await Task.Delay(10);
        }

        Assert.True(token.IsCancellationRequested);

        // A password typed in the dead session: no "waiting for the answer", nothing sent.
        typed.SetResult("xk7p2q");
        await Task.Delay(200);
        Assert.Equal(DeskPhase.PasswordNeeded, phases.Last());
        Assert.DoesNotContain(DeskPhase.WaitingForConfirmation, phases);
        Assert.Equal(DeskPhase.PasswordNeeded, screen.Phase);
    }

    [Fact]
    public async Task TheOtherComputerGoingAwayAfterThePictureEndsTheSessionInGerman()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = DeskConnection(account);
        using var screenServer = FakeScreenServer.Install();
        var (callbacks, _, _) = Callbacks(_ => "x");

        await using var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await screenServer.Far;
        await FakeScreenServer.Receive(far);
        await FakeScreenServer.Send(far, DeskOps.Auth, new() { ["passwordRequired"] = false });
        await FakeScreenServer.Send(far, DeskOps.Accepted, new());
        await FakeScreenServer.Send(far, "screen.ready", new() { ["width"] = 2, ["height"] = 2 });
        await connecting.WaitAsync(TimeSpan.FromSeconds(5));
        var running = screen.RunAsync(CancellationToken.None);

        await FakeScreenServer.Send(far, "screen.error", new() { ["message"] = "The connection to the host was lost." });

        var reason = await running.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("Der andere PC ist nicht mehr mit dem Server verbunden.", reason);
    }

    [Fact]
    public async Task GivingUpAtThePasswordEndsTheConnectionWithoutAnError()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = DeskConnection(account);
        using var screenServer = FakeScreenServer.Install();
        var (callbacks, _, prompts) = Callbacks(_ => null);

        await using var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await screenServer.Far;
        await FakeScreenServer.Receive(far);
        await FakeScreenServer.Send(far, DeskOps.Auth, new() { ["passwordRequired"] = true });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connecting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Single(prompts);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "gibt es auf")]
    [InlineData(HttpStatusCode.Forbidden, "nicht steuern")]
    [InlineData(HttpStatusCode.BadGateway, "erreicht den PC")]
    [InlineData(HttpStatusCode.Unauthorized, "nicht mehr angemeldet")]
    public async Task AServerThatRefusesTheSocketIsExplainedAtTheDeskId(HttpStatusCode status, string words)
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = DeskConnection(account);
        using var screenServer = FakeScreenServer.Install();
        screenServer.Refuse = status;
        var (callbacks, _, _) = Callbacks(_ => "x");

        await using var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var refused = await Assert.ThrowsAsync<BusinessException>(() => screen.ConnectAsync(CancellationToken.None));

        Assert.Contains(words, refused.Message, StringComparison.Ordinal);
        if (status != HttpStatusCode.Unauthorized)
        {
            Assert.Contains("482 915 307", refused.Message, StringComparison.Ordinal);
        }

        // A 401 means the server signed this computer out: the account says so, the next use asks to sign in.
        Assert.Equal(status != HttpStatusCode.Unauthorized, DeskServers.Find(account.Id)!.IsSignedIn);
    }

    [Fact]
    public async Task ASessionNeedsAnAccountThatIsSignedInAndANineDigitId()
    {
        using var data = new TestData();
        var account = Add(new FakeDeskServer());
        var connection = DeskConnection(account);
        var callbacks = Callbacks(_ => null).Callbacks;

        var notSignedIn = Assert.Throws<BusinessException>(() => MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks));
        Assert.Contains("nicht angemeldet", notSignedIn.Message, StringComparison.Ordinal);

        // The account is per computer: a connection that came with the cloud and names none of this computer's.
        var foreign = connection with { DeskAccountId = Guid.NewGuid(), DeskServerUrl = "" };
        var unknown = Assert.Throws<BusinessException>(() => MatgateScreen.ForDesk(foreign, 0, 0, new RecordingHost(), callbacks));
        Assert.Contains("nicht eingerichtet", unknown.Message, StringComparison.Ordinal);
        Assert.Throws<BusinessException>(() => MatgateScreen.ForDesk(connection with { Host = "12" }, 0, 0, new RecordingHost(), callbacks));
        Assert.Throws<BusinessException>(() => MatgateScreen.ForDesk(connection with { Protocol = ConnectionProtocol.Rdp }, 0, 0, new RecordingHost(), callbacks));

        // Desk sessions need their callbacks: the password is asked of somebody.
        await Assert.ThrowsAsync<BusinessException>(() => SessionTargets.BackendAsync(connection, SessionTargets.LoginOf(connection), 0, 0, new RecordingHost(), CancellationToken.None));
    }

    [Fact]
    public void ADeskIdIsTypedWithSpacesAndShownInGroups()
    {
        Assert.Equal("482915307", DeskApi.ParseId("482 915 307"));
        Assert.Equal("482915307", DeskApi.ParseId(" 482-915-307 "));
        Assert.Null(DeskApi.ParseId("48291530"));
        Assert.Null(DeskApi.ParseId("48291530a"));
        Assert.Equal("482 915 307", DeskApi.FormatId("482915307"));
    }

    [Fact]
    public void TheSocketAddressNamesTheDeskIdTheSessionAndThePicture()
    {
        var uri = MatgateScreen.DeskUri("http://127.0.0.1:18300/", "482915307", "dabc", 1920, -5);

        Assert.Equal("ws://127.0.0.1:18300/app/api/desk/482915307/screen?session=dabc&picture=tiles&fitWidth=1920&fitHeight=0", uri.ToString());
    }

    private sealed class RecordingHost : Matgate.Display.IScreenHost
    {
        public List<(int X, int Y, int Width, int Height)> Dirty { get; } = [];

        void Matgate.Display.IScreenHost.Dirty(int x, int y, int width, int height) => Dirty.Add((x, y, width, height));

        public void Cursor(int hotX, int hotY, int width, int height, ReadOnlySpan<byte> rgba)
        {
        }

        public void CursorHidden(bool hidden)
        {
        }

        public void CursorDefault()
        {
        }

        public void Event(string op, JsonObject data, ReadOnlyMemory<byte> payload = default)
        {
        }

        public void Status(string state, string? message = null)
        {
        }

        public Task<Matgate.Display.ScreenCredentials?> AskAsync(string[] need, string userName, string domain, bool failed, CancellationToken cancellationToken) =>
            Task.FromResult<Matgate.Display.ScreenCredentials?>(null);

        public void Audio(ReadOnlySpan<byte> pcm, int rate, int channels)
        {
        }

        public (int Width, int Height) WantedSize() => (0, 0);

        public void Log(string message)
        {
        }
    }
}
