using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Mat.Remote.Contracts.Desk;
using ThixGate.Core.Business;
using ThixGate.Core.Infrastructure;
using ThixGate.Core.Models;

namespace ThixGate.Tests;

/// <summary>
/// The modes of a desk session (Matgate's docs/thixdesk-plan.md, step 10): "Steuern" and "Nur ansehen" in the hello, what a watching viewer never sends,
/// "Steuerung anfordern" and its answers, a server or host that does not know the modes. The fake plays the server and the other computer.
/// </summary>
public sealed partial class DeskTests
{
    private sealed class OpenSession(MatgateScreen screen, WebSocket far, string session, JsonObject hello, ConcurrentQueue<DeskModeChange> changes)
    {
        public MatgateScreen Screen => screen;

        public WebSocket Far => far;

        public string Session => session;

        /// <summary>The hello the viewer started with.</summary>
        public JsonObject Hello => hello;

        public ConcurrentQueue<DeskModeChange> Changes => changes;

        public Task Send(string op, JsonObject data)
        {
            data["session"] = session;
            return FakeScreenServer.Send(far, op, data);
        }

        public async Task WaitAsync(Func<bool> condition)
        {
            for (var until = DateTime.UtcNow.AddSeconds(5); DateTime.UtcNow < until && !condition();)
            {
                await Task.Delay(10);
            }

            Assert.True(condition(), "what the test waited for did not happen in 5 seconds");
        }

        /// <summary>A piece of the screen goes to the viewer; its acknowledgement is the next thing the far end gets - so nothing else was sent before it.</summary>
        public async Task AssertNothingWasSentSoFarAsync()
        {
            var pixels = new byte[] { 1, 2, 3, 0 };
            await FakeScreenServer.Send(far, ScreenTiles.Op, new() { ["seq"] = 41, ["format"] = ScreenTiles.Format, ["x"] = 0, ["y"] = 0, ["width"] = 1, ["height"] = 1, ["screenWidth"] = 2, ["screenHeight"] = 2 }, ScreenTiles.Pack(pixels, 4, 0, 0, 1, 1));
            var next = await FakeScreenServer.Receive(far);
            Assert.Equal(("screen.ack", 41L), (next.Op, next.Data["seq"]!.GetValue<long>()));
        }
    }

    private static async Task<OpenSession> OpenAsync(RemoteConnection connection, FakeScreenServer server, JsonObject? accepted = null, bool answerHello = true)
    {
        var changes = new ConcurrentQueue<DeskModeChange>();
        var callbacks = new DeskScreenCallbacks
        {
            AskPassword = (_, _) => Task.FromResult<string?>("x"),
            ModeChanged = changes.Enqueue,
        };
        var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await server.Far;
        var hello = await FakeScreenServer.Receive(far);
        Assert.Equal(DeskOps.Hello, hello.Op);
        var session = hello.Data["session"]!.GetValue<string>();
        var open = new OpenSession(screen, far, session, hello.Data, changes);
        if (answerHello)
        {
            await open.Send(DeskOps.Auth, new() { ["passwordRequired"] = false });
            await open.Send(DeskOps.Accepted, accepted ?? []);
            await open.Send("screen.ready", new() { ["width"] = 2, ["height"] = 2 });
            await connecting.WaitAsync(TimeSpan.FromSeconds(5));
        }

        return open;
    }

    private static RemoteConnection ViewOnly(RemoteConnection connection) => LibraryService.SaveConnection(connection with { DeskViewOnly = true });

    [Fact]
    public async Task AControllingSessionSendsItsWishInTheHelloAndSendsInputLikeBefore()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        using var server = FakeScreenServer.Install();

        var open = await OpenAsync(DeskConnection(account), server, new() { ["mode"] = "control" });
        await using var screen = open.Screen;

        Assert.Equal(DeskModes.Control, open.Hello["mode"]!.GetValue<string>());
        Assert.Equal(DeskModes.Control, screen.Mode);
        Assert.False(screen.CanRequestControl);
        Assert.False(screen.RequestControl());
        screen.Input(new() { ["t"] = "k", ["s"] = 30 });
        Assert.Equal("screen.input", (await FakeScreenServer.Receive(open.Far)).Op);
        screen.SecureAttention();
        Assert.Equal("screen.sas", (await FakeScreenServer.Receive(open.Far)).Op);
    }

    [Fact]
    public async Task AWatchingSessionSendsNothingThatReachesTheOtherComputer()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = ViewOnly(DeskConnection(account));
        using var server = FakeScreenServer.Install();

        var open = await OpenAsync(connection, server, new() { ["mode"] = "view" });
        await using var screen = open.Screen;

        // The hello asks for "view"; the host says "view".
        Assert.Equal(DeskModes.View, open.Hello["mode"]!.GetValue<string>());
        Assert.Equal(DeskModes.View, screen.Mode);
        await open.WaitAsync(() => open.Changes.Count == 1);
        Assert.Equal(new DeskModeChange(DeskModes.View, DeskModeReasons.Start), open.Changes.Single());

        // No pointer, no key, no Strg+Alt+Entf, no clipboard (a desk session has none yet): the next thing the far end gets is the picture's acknowledgement.
        screen.Input(new() { ["t"] = "m", ["x"] = 1, ["y"] = 1 });
        screen.Input(new() { ["t"] = "k", ["s"] = 30 });
        screen.Input(new() { ["t"] = "r" });
        screen.SecureAttention();
        screen.Clip("screen.clip.set", new() { ["kind"] = "text" }, new byte[] { 65 });
        await open.AssertNothingWasSentSoFarAsync();
    }

    [Fact]
    public async Task RequestingControlAsksOnceAndTheAnswersMoveTheModeInBothDirections()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = ViewOnly(DeskConnection(account));
        using var server = FakeScreenServer.Install();
        var open = await OpenAsync(connection, server, new() { ["mode"] = "view" });
        await using var screen = open.Screen;
        await open.WaitAsync(() => open.Changes.Count == 1);

        // "Steuerung anfordern": one request goes to the other computer, a second one while it waits does not.
        Assert.True(screen.CanRequestControl);
        Assert.True(screen.RequestControl());
        var asked = await FakeScreenServer.Receive(open.Far);
        Assert.Equal((DeskOps.RequestControl, open.Session), (asked.Op, asked.Data["session"]!.GetValue<string>()));
        Assert.True(screen.ControlRequested);
        Assert.False(screen.CanRequestControl);
        Assert.False(screen.RequestControl());

        // The person says no: still watching, the wish is answered in words and may be made again.
        await open.Send(DeskOps.Mode, new() { ["mode"] = "view", ["reason"] = "declined" });
        await open.WaitAsync(() => open.Changes.Count == 2);
        Assert.Equal(new DeskModeChange(DeskModes.View, DeskModeReasons.Declined), open.Changes.Last());
        Assert.Contains("abgelehnt", MatgateScreen.ModeText(DeskModeReasons.Declined), StringComparison.Ordinal);
        Assert.False(screen.ControlRequested);
        Assert.True(screen.RequestControl());
        Assert.Equal(DeskOps.RequestControl, (await FakeScreenServer.Receive(open.Far)).Op);

        // The person says yes: control. Now input goes, and there is nothing more to ask for.
        await open.Send(DeskOps.Mode, new() { ["mode"] = "control", ["reason"] = "granted" });
        await open.WaitAsync(() => screen.Mode == DeskModes.Control);
        Assert.False(screen.CanRequestControl);
        Assert.False(screen.ControlRequested);
        screen.Input(new() { ["t"] = "k", ["s"] = 30 });
        Assert.Equal("screen.input", (await FakeScreenServer.Receive(open.Far)).Op);

        // The person takes control back ("Nur noch ansehen lassen"): the session stays, input stops, the viewer may ask again.
        await open.Send(DeskOps.Mode, new() { ["mode"] = "view", ["reason"] = "revoked" });
        await open.WaitAsync(() => screen.Mode == DeskModes.View);
        Assert.Equal(new DeskModeChange(DeskModes.View, DeskModeReasons.Revoked), open.Changes.Last());
        screen.Input(new() { ["t"] = "k", ["s"] = 31 });
        screen.SecureAttention();
        await open.AssertNothingWasSentSoFarAsync();
        Assert.True(screen.CanRequestControl);
    }

    [Theory]
    [InlineData("timeout", "niemand")]
    [InlineData("unsupported", "älteres Programm")]
    [InlineData("notallowed", "nur ansehen")]
    [InlineData("declined", "abgelehnt")]
    [InlineData("revoked", "zurückgenommen")]
    [InlineData("granted", "Steuerung erlaubt")]
    public void EveryAnswerHasWords(string reason, string words)
    {
        Assert.Contains(words, MatgateScreen.ModeText(reason), StringComparison.Ordinal);
        Assert.Null(MatgateScreen.ModeText(DeskModeReasons.Start));
    }

    [Fact]
    public async Task ThatTheHostGivesLessIsFollowedAndThatSomethingGivesMoreIsNot()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        using var server = FakeScreenServer.Install();

        // Steuern asked for, the host lets the viewer only watch (a device the person may only watch, a host that decided so).
        var less = await OpenAsync(DeskConnection(account), server, new() { ["mode"] = "view" });
        await using (less.Screen)
        {
            Assert.Equal(DeskModes.View, less.Screen.Mode);
            Assert.True(less.Screen.CanRequestControl);
            less.Screen.Input(new() { ["t"] = "k", ["s"] = 30 });
            await less.AssertNothingWasSentSoFarAsync();
        }

        // Nur ansehen asked for: neither an acceptance with "control" nor a mode "control" that is no answer to a request makes it control.
        server.Dispose();
        using var again = FakeScreenServer.Install();
        var watch = ViewOnly(DeskConnection(account, "731 640 258", "KASSE"));
        var more = await OpenAsync(watch, again, new() { ["mode"] = "control" });
        await using (more.Screen)
        {
            Assert.Equal(DeskModes.View, more.Screen.Mode);
            await more.Send(DeskOps.Mode, new() { ["mode"] = "control", ["reason"] = "start" });
            await more.Send(DeskOps.Mode, new() { ["mode"] = "control", ["reason"] = "declined" });
            await more.WaitAsync(() => more.Changes.Count >= 3);
            Assert.All(more.Changes, change => Assert.Equal(DeskModes.View, change.Mode));
            Assert.Equal(DeskModes.View, more.Screen.Mode);
            more.Screen.Input(new() { ["t"] = "k", ["s"] = 30 });
            await more.AssertNothingWasSentSoFarAsync();
        }
    }

    [Fact]
    public async Task AHostThatCannotBeOnlyWatchedIsExplainedWithTheWayOut()
    {
        using var data = new TestData();
        var account = await SignedInAsync(new FakeDeskServer());
        var connection = ViewOnly(DeskConnection(account));
        using var server = FakeScreenServer.Install();
        var callbacks = new DeskScreenCallbacks { AskPassword = (_, _) => Task.FromResult<string?>("x") };

        await using var screen = MatgateScreen.ForDesk(connection, 0, 0, new RecordingHost(), callbacks);
        var connecting = screen.ConnectAsync(CancellationToken.None);
        var far = await server.Far;
        await FakeScreenServer.Receive(far);
        await FakeScreenServer.Send(far, DeskOps.Denied, new() { ["reason"] = DeskDeniedReasons.ViewUnsupported });

        var denied = await Assert.ThrowsAsync<DeskDeniedException>(() => connecting.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(DeskDeniedReasons.ViewUnsupported, denied.Reason);
        Assert.False(denied.IsDeclined);
        Assert.Contains("„Nur ansehen“ nicht", denied.Message, StringComparison.Ordinal);
        Assert.Contains("stattdessen steuern", denied.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AServerWithoutModesGetsTheOldHelloAndRefusesToWatchBeforeConnecting()
    {
        using var data = new TestData();
        var features = DeskApi.Features.Where(feature => feature != DeskApi.FeatureViewMode).ToList();
        var fake = new FakeDeskServer { Info = new DeskInfo(1, DeskApi.KindMatgate, "Matgate Alt", "0.70.0", true, features) };
        var account = await SignedInAsync(fake);
        Assert.False(account.CanViewOnly);
        using var server = FakeScreenServer.Install();

        // Steuern: the hello of before the modes (no "mode"), no modes anywhere, and a desk.mode that arrives anyway moves nothing.
        var open = await OpenAsync(DeskConnection(account), server);
        await using (open.Screen)
        {
            Assert.False(open.Hello.ContainsKey("mode"));
            Assert.Equal(DeskModes.Control, open.Screen.Mode);
            Assert.False(open.Screen.CanRequestControl);
            await open.Send(DeskOps.Mode, new() { ["mode"] = "view", ["reason"] = "revoked" });
            await Task.Delay(100);
            Assert.Equal(DeskModes.Control, open.Screen.Mode);
            Assert.Empty(open.Changes);
            open.Screen.Input(new() { ["t"] = "k", ["s"] = 30 });
            Assert.Equal("screen.input", (await FakeScreenServer.Receive(open.Far)).Op);
        }

        // Nur ansehen would let the viewer control whatever this program sends: it is refused with the reason, no socket is opened.
        var watch = ViewOnly(DeskConnection(account, "731 640 258", "KASSE"));
        var callbacks = new DeskScreenCallbacks { AskPassword = (_, _) => Task.FromResult<string?>("x") };
        await using var screen = MatgateScreen.ForDesk(watch, 0, 0, new RecordingHost(), callbacks);
        var refused = await Assert.ThrowsAsync<BusinessException>(() => screen.ConnectAsync(CancellationToken.None));
        Assert.Contains("kennt „Nur ansehen“ nicht", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnAccountFromBeforeTheFeaturesWereKeptAsksTheServerAgainWhenItMattersAndRemembersTheAnswer()
    {
        using var data = new TestData();
        var fake = new FakeDeskServer();
        var account = await SignedInAsync(fake);
        // The way it was saved by an older ThixGate: no features.
        SettingsService.UpdateDeskAccounts(list => [.. list.Select(item => item with { Features = [] })]);
        Assert.False(DeskServers.Find(account.Id)!.CanViewOnly);
        var watch = ViewOnly(DeskConnection(account));
        using var server = FakeScreenServer.Install();

        var open = await OpenAsync(watch, server, new() { ["mode"] = "view" });
        await using (open.Screen)
        {
            Assert.Equal(DeskModes.View, open.Hello["mode"]!.GetValue<string>());
            Assert.Equal(DeskModes.View, open.Screen.Mode);
        }

        Assert.True(DeskServers.Find(account.Id)!.CanViewOnly);
    }

    [Fact]
    public async Task AServerThatCannotBeReachedForTheFeatureCheckSaysSoInsteadOfSayingItLacksTheMode()
    {
        using var data = new TestData();
        var fake = new FakeDeskServer();
        var account = await SignedInAsync(fake);
        SettingsService.UpdateDeskAccounts(list => [.. list.Select(item => item with { Features = [] })]);
        var watch = ViewOnly(DeskConnection(account));
        fake.Unreachable = true;

        await using var screen = MatgateScreen.ForDesk(watch, 0, 0, new RecordingHost(), new DeskScreenCallbacks { AskPassword = (_, _) => Task.FromResult<string?>(null) });
        var refused = await Assert.ThrowsAsync<BusinessException>(() => screen.ConnectAsync(CancellationToken.None));

        Assert.Contains("nicht erreichbar", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheModeBelongsToADeskConnectionAndTheServerFeaturesAreKeptWithTheAccount()
    {
        using var data = new TestData();
        var account = Add(new FakeDeskServer());
        Assert.Contains(DeskApi.FeatureViewMode, account.Features);
        Assert.Contains(DeskApi.FeaturePcId, account.Features);

        var saved = ViewOnly(DeskConnection(account));
        Assert.True(LibraryService.FindConnection(saved.Id)!.DeskViewOnly);

        // Any other protocol has no mode of this kind.
        var rdp = LibraryService.SaveConnection(saved with { Id = Guid.NewGuid(), Protocol = ConnectionProtocol.Rdp, Host = "pc.lab" });
        Assert.False(rdp.DeskViewOnly);

        // A new check updates what the server can do.
        var fake = new FakeDeskServer { Info = new DeskInfo(1, DeskApi.KindMatDesk, "MatDesk", "0.2.0", true, [DeskApi.FeatureScreen]) };
        DeskServers.HandlerForTests = () => fake;
        await DeskServers.RecheckAsync(account.Id);
        Assert.Equal([DeskApi.FeatureScreen], DeskServers.Find(account.Id)!.Features);
        Assert.False(DeskServers.Find(account.Id)!.CanViewOnly);
    }
}
