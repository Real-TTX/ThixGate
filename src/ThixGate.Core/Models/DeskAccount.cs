namespace ThixGate.Core.Models;

/// <summary>
/// A server that speaks the Desk-API v1 (Matgate or MatDesk; docs/thixdesk-plan.md in Matgate), as this computer knows it.
/// Found by <c>GET /app/api/desk/info</c>; after the sign-in in the browser (<c>/app/authorize</c>, <c>client_id=thixdesk</c> - the Desk-API
/// takes no other app's token) it has a device there. The device token is stored protected (Windows DPAPI value in
/// <see cref="ProtectedToken"/>, macOS Keychain), never in clear. Per computer: it does not sync.
/// </summary>
public sealed record DeskAccount
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>A name for people ("Support Büro"); the name the server reports when the user leaves it empty.</summary>
    public string Name { get; init; } = "";

    /// <summary>https://desk.example.com</summary>
    public string ServerUrl { get; init; } = "";

    /// <summary>What the server is: "matgate" or "matdesk" (from <c>/app/api/desk/info</c>).</summary>
    public string Kind { get; init; } = "";

    /// <summary>The version the server answered at the last check.</summary>
    public string Version { get; init; } = "";

    /// <summary>
    /// What the server said it can carry at the last check (<c>features</c> of <c>/app/api/desk/info</c>: "viewmode", "pcid", ...). Empty for an account
    /// saved before ThixGate knew them: the session then asks the server again when it needs to know (<see cref="CanViewOnly"/>).
    /// </summary>
    public IReadOnlyList<string> Features { get; init; } = [];

    /// <summary>The server knows the modes "Steuern" and "Nur ansehen" (Desk-API feature <c>viewmode</c>: Matgate 0.71, a MatDesk with it).</summary>
    public bool CanViewOnly => Features.Contains(Mat.Remote.Contracts.Desk.DeskApi.FeatureViewMode, StringComparer.Ordinal);

    public DateTimeOffset? LastChecked { get; init; }

    /// <summary>The user on the server (filled in by the sign-in).</summary>
    public string UserName { get; init; } = "";

    /// <summary>The name the server shows for the signed-in user.</summary>
    public string DisplayName { get; init; } = "";

    /// <summary>This computer's device on the server; null: not signed in.</summary>
    public Guid? DeviceId { get; init; }

    /// <summary>The device token, protected for this user (Windows DPAPI); on macOS it lives in the Keychain.</summary>
    public string ProtectedToken { get; init; } = "";

    public bool IsSignedIn => DeviceId is not null;
}
