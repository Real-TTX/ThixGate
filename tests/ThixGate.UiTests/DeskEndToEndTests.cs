using System.Net;
using System.Text.RegularExpressions;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ThixGate.Core.Business;
using ThixGate.Core.Models;
using ThixGate.Dialogs;
using ThixGate.Sessions;

namespace ThixGate.UiTests;

/// <summary>
/// The connection type "Desk" against a real desk server and a real desk host (Matgate's docs/thixdesk-plan.md, step 9.4): the app sign-in
/// through Matgate's pages (a browser of HttpClient: sign-in form, "zulassen", back to 127.0.0.1), and a session with a host started with
/// <c>matgate-agent desk --server &lt;address&gt;</c>: the password (a wrong one first), the question at the host, the picture.
/// Opt-in - Matgate native (<c>dotnet run --project external/Matgate/Matgate</c> with <c>MATGATE_DATA_DIR</c>, <c>MATGATE_ADMIN_USER</c>,
/// <c>MATGATE_ADMIN_PASSWORD</c>, <c>ASPNETCORE_URLS=http://127.0.0.1:18300</c>) and the agent, whose console answers y to every question:
/// THIXGATE_E2E_DESK (address), THIXGATE_E2E_DESK_USER, THIXGATE_E2E_DESK_PASSWORD (the user of the server) and THIXGATE_E2E_HOST_ID,
/// THIXGATE_E2E_HOST_PASSWORD (what the agent shows). THIXGATE_E2E_DECLINE_ID (and _DECLINE_PASSWORD) is a second host whose console says no.
/// Start the agents with <c>MATGATE_AGENT_SCREEN_TEST=1</c>: they then show a generated picture and only report input - without it the host shows
/// the REAL screen of the computer and takes the mouse and keys, so the test sends none unless THIXGATE_E2E_SEND_INPUT=1 (which says: the host is in
/// test mode).
/// </summary>
public sealed partial class DeskEndToEndTests
{
    private static readonly string? Server = Environment.GetEnvironmentVariable("THIXGATE_E2E_DESK");
    private static readonly string User = Environment.GetEnvironmentVariable("THIXGATE_E2E_DESK_USER") ?? "";
    private static readonly string Password = Environment.GetEnvironmentVariable("THIXGATE_E2E_DESK_PASSWORD") ?? "";
    private static readonly string HostId = Environment.GetEnvironmentVariable("THIXGATE_E2E_HOST_ID") ?? "";
    private static readonly string HostPassword = Environment.GetEnvironmentVariable("THIXGATE_E2E_HOST_PASSWORD") ?? "";
    private static readonly string DeclineId = Environment.GetEnvironmentVariable("THIXGATE_E2E_DECLINE_ID") ?? "";
    private static readonly bool SendInput = Environment.GetEnvironmentVariable("THIXGATE_E2E_SEND_INPUT") == "1";

    [AvaloniaFact]
    public void A_desk_connection_shows_the_screen_of_the_host_after_the_password_and_the_question()
    {
        if (Server is null)
        {
            return; // opt-in
        }

        using var data = new TestData();
        SettingsService.Update(settings => settings with { ConfirmCloseSession = false });
        var save = DeskServers.SaveAsync(new DeskAccount { Name = "Matgate Test", ServerUrl = Server });
        Wait(save, TimeSpan.FromSeconds(30));
        var account = save.Result;
        Assert.Equal(("matgate", true), (account.Kind, account.Version.Length > 0));

        var signIn = DeskServers.SignInAsync(account.Id, url => _ = Task.Run(() => AllowInBrowserAsync(url)));
        Wait(signIn, TimeSpan.FromSeconds(60));
        account = signIn.Result;
        Assert.True(account.IsSignedIn);
        Assert.Equal(User, account.UserName);

        // A wrong password first: the host says so and asks again; then the right one, then the question at the host (its console says y).
        var connection = LibraryService.SaveConnection(new RemoteConnection { Name = "E2E-PC", Protocol = ConnectionProtocol.Desk, Host = HostId, DeskAccountId = account.Id });
        var window = SessionWindow.Show(connection);
        try
        {
            WaitUntil(() => PasswordDialog.Current is not null, TimeSpan.FromSeconds(30), "the password dialog");
            Screenshot(window, "e2e-desk-password");
            var first = PasswordDialog.Current!;
            first.Answer("falsch1");
            WaitUntil(() => PasswordDialog.Current is not null && !ReferenceEquals(PasswordDialog.Current, first), TimeSpan.FromSeconds(30), "the second password dialog (after a wrong password)");
            PasswordDialog.Current!.Answer(HostPassword);
            WaitUntil(() => window.IsConnected && window.HasPicture, TimeSpan.FromSeconds(60), "the picture");

            for (var settle = DateTime.UtcNow.AddSeconds(2); DateTime.UtcNow < settle;)
            {
                Pump();
            }

            Screenshot(window, "e2e-desk-picture");
            Assert.True(window.IsConnected, $"not connected: {window.StateText}");
            Assert.True(window.HasPicture, $"no picture ({window.LastDrawError})");
            Assert.True(window.PictureSize.Width >= 640, $"picture {window.PictureSize}");

            // Mouse and keys: the host takes them (the session stays up) - only against a host in test mode, never at a real screen.
            if (SendInput)
            {
                window.View.SendInput(new System.Text.Json.Nodes.JsonObject { ["t"] = "m", ["x"] = 100, ["y"] = 100 });
                window.View.SendInput(new System.Text.Json.Nodes.JsonObject { ["t"] = "b", ["b"] = 0, ["d"] = true });
                window.View.SendInput(new System.Text.Json.Nodes.JsonObject { ["t"] = "b", ["b"] = 0, ["d"] = false });
                for (var settle = DateTime.UtcNow.AddSeconds(1); DateTime.UtcNow < settle;)
                {
                    Pump();
                }

                Assert.True(window.IsConnected, $"the session ended after the input: {window.StateText}");
            }

            window.View.MeasureStatus();
            Assert.NotNull(window.View.LatestStatus);
        }
        finally
        {
            window.Close();
        }

        for (var round = 0; round < 20; round++)
        {
            Pump();
        }

        // A host whose console says no: "Abgelehnt".
        if (DeclineId.Length > 0)
        {
            var declining = LibraryService.SaveConnection(new RemoteConnection { Name = "E2E-NEIN", Protocol = ConnectionProtocol.Desk, Host = DeclineId, DeskAccountId = account.Id });
            var declined = SessionWindow.Show(declining);
            try
            {
                // The password first (the person is asked only after it), then the host's console says no.
                WaitUntil(() => PasswordDialog.Current is not null, TimeSpan.FromSeconds(30), "the password dialog of the declining host");
                PasswordDialog.Current!.Answer(Environment.GetEnvironmentVariable("THIXGATE_E2E_DECLINE_PASSWORD") ?? "");
                WaitUntil(() => declined.View.StateText == "Abgelehnt", TimeSpan.FromSeconds(30), $"Abgelehnt (state: {declined.View.StateText})");
                Screenshot(declined, "e2e-desk-declined");
                Assert.Contains("abgelehnt", declined.View.OverlayText, StringComparison.Ordinal);
            }
            finally
            {
                declined.Close();
            }
        }

        var signOut = DeskServers.SignOutAsync(account.Id);
        Wait(signOut, TimeSpan.FromSeconds(15));
        Assert.False(DeskServers.Find(account.Id)!.IsSignedIn);
    }

    // What a person does in the browser: signs in to Matgate, presses "Zulassen"; the browser follows back to ThixGate.
    private static async Task AllowInBrowserAsync(string authorizeUrl)
    {
        using var handler = new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = false };
        using var browser = new HttpClient(handler);
        var authorize = new Uri(authorizeUrl);
        var login = await browser.PostAsync(new Uri(authorize, "/login"), new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["username"] = User,
            ["password"] = Password,
            ["returnUrl"] = authorize.PathAndQuery,
        }));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);

        var page = await browser.GetStringAsync(authorize);
        Assert.Contains("data-app-allow", page, StringComparison.Ordinal);
        var fields = HiddenField().Matches(page)
            .GroupBy(match => match.Groups[1].Value)
            .ToDictionary(group => group.Key, group => WebUtility.HtmlDecode(group.First().Groups[2].Value));
        fields["decision"] = "allow";
        var answer = await browser.PostAsync(new Uri(authorize, "/app/authorize"), new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        var back = answer.Headers.Location!;
        Assert.Equal("127.0.0.1", back.Host);
        await browser.GetStringAsync(back);
    }

    private static void Screenshot(SessionWindow window, string name)
    {
        if (Environment.GetEnvironmentVariable("THIXGATE_SCREENSHOTS") is { } shots)
        {
            Directory.CreateDirectory(shots);
            Pump();
            window.CaptureRenderedFrame()?.Save(Path.Combine(shots, $"{name}.png"));
        }
    }

    private static void WaitUntil(Func<bool> condition, TimeSpan timeout, string what)
    {
        for (var until = DateTime.UtcNow + timeout; DateTime.UtcNow < until && !condition();)
        {
            Pump();
        }

        Assert.True(condition(), $"timed out waiting for {what}");
    }

    private static void Wait(Task task, TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (!task.IsCompleted && DateTime.UtcNow < until)
        {
            Pump();
        }

        Assert.True(task.IsCompleted, "timed out");
        task.GetAwaiter().GetResult();
    }

    private static void Pump()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(50);
    }

    [GeneratedRegex("""<input type="hidden" name="([^"]+)" value="([^"]*)">""")]
    private static partial Regex HiddenField();
}
