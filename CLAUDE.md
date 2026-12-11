# CLAUDE.md

Guidance for working in this repository. Keep it in sync with the code: update it whenever architecture, interfaces or conventions change.

## What MatGate is

A **remote manager** for **Windows and macOS** (like Royal TS / mRemoteNG, in the line of the Thix apps): folders, connections (RDP,
VNC, SSH; files over SFTP, FTP, SMB, WebDAV; websites; databases SQL Server, MySQL, PostgreSQL) and saved credentials in one library;
every connection opens as a tab of MatGate's main window (or a window of its own; SSH optionally in the system's terminal): Remote
Desktop and VNC with Matgate's engine, SSH in MatGate's own terminal, files and databases with Matgate's clients (Mat.Remote/Files,
Mat.Remote/Database), websites in the system's browser engine (WebView2 on Windows, WKWebView on macOS). **Matgate first:** the remote engine is Matgate's own (`Mat.Remote`, submodule `external/Matgate`), so a connection
means the same in both and an engine fix lands once. MatGate is the **on-premise** alternative: it needs no Matgate. Optional:
**ThixCloud** (MatCloud, sibling repository `../MatCloud`, app id `gate`, general sync) keeps folders, connections and credentials –
never a password – the same on every device; **Matgate** accounts (app API of Matgate 0.58+: sign-in in the browser, its library, connecting through its relay or as a session on Matgate, writing connections back; see
`docs/matgate-plan.md` in Matgate); **Desk servers** (Matgate 0.66+, MatDesk - everything that speaks the Desk-API v1, found by `/app/api/desk/info`) for the connection type **Desk** (Desk-ID @ account: a computer that shares its screen with a supporter - QuickDesk, MatDesk "share this PC", an agent in desk mode - shown in the same viewer as a remote desktop, with the handshake of the Desk-API: password, question at the other computer; Matgate's `docs/matdesk-plan.md`, step 9.4; modes "Steuern" / "Nur ansehen" with "Steuerung anfordern", step 10). UI language German; code, comments and identifiers English.

Stack: **.NET 10**, C#, **Avalonia 11.3** with **MatDesktop** (the desktop toolkit of MatDesign, a COPY in `src/MatGate/MatDesktop/`),
xUnit (+ Avalonia.Headless). The scaffolding (setup, updates, autostart, tray, self test, snapshots, CI) comes from ThixSync / ThixTunnel;
the app follows MatDesign's rules DESK, TRAY, SETUP.

## Build / run / test

- Clone with the engine: `git clone --recurse-submodules …` (or `git submodule update --init`).
- `dotnet build MatGate.slnx` – expected: 0 warnings, 0 errors. On Windows the projects target `net10.0-windows10.0.19041.0`,
  elsewhere `net10.0` (`DesktopTargetFramework`); `Mat.Remote` stays `net10.0`.
- `dotnet test MatGate.slnx`:
  - `tests/MatGate.Tests` (no UI): library with every check and policy, vault, import/export (.thixgate.json, .rdp), engine targets,
    SSH arguments, the sync of two computers against `FakeCloud`, Matgate (`MatgateTests`: sign-in with PKCE against a fake, library + ETag, take-over, relay, writing back, the session on Matgate over a WebSocket pair), setup/autostart/updates (`PlatformTests`).
  - `tests/MatGate.UiTests`: the UI headless (every page light/dark, the forms, toolbar, tray, snapshot, key map, the copies of MatDesktop
    and of MatCloud's contract unchanged, no window writes a colour of its own; `MATGATE_SCREENSHOTS=<folder>` keeps screenshots).
  - `SessionEndToEndTests` (opt-in): real sessions against Matgate's test desktop (`external/Matgate/tests/desktop`: xrdp 3389, FreeRDP
    shadow with NLA 3390, TigerVNC 5901). `docker build -t matgate-e2e-desktop external/Matgate/tests/desktop`,
    `docker run -d -p 13389:3389 -p 13390:3390 -p 15901:5901 matgate-e2e-desktop`, then `MATGATE_E2E_DESKTOP=127.0.0.1`,
    `MATGATE_E2E_PORTS=13389,13390,15901`. `SessionLocalEndToEndTests` types into the xterm of the session (US layout): the clipboard
    both ways (xclip), the status, the full-screen bar; the drive only with `MATGATE_E2E_DRIVE=1` (xrdp must mount it with FUSE: run
    the container with `--device /dev/fuse --cap-add SYS_ADMIN`; in Docker Desktop xrdp sees the drive but does not mount it).
  - SSH (opt-in, `TerminalTests` and `SessionEndToEndTests`): `docker run -d -p 12222:2222 -e USER_NAME=demo -e USER_PASSWORD=demo-only-pw
    -e PASSWORD_ACCESS=true lscr.io/linuxserver/openssh-server` (Matgate's test SSH server), then `MATGATE_E2E_SSH=127.0.0.1:12222`.
  - Files and databases (opt-in, `FilesDatabasesWebTests` and `UiTests.Panels`): `MATGATE_E2E_FILES=1`, `MATGATE_E2E_DB=1` against
    test-only containers: SFTP = the SSH container above, `docker run -d -p 1445:445 dperson/samba -u "demo;demo-only-pw" -s "daten;/share;yes;no;no;demo" -p`,
    `docker run -d -p 12121:21 -p 21000-21010:21000-21010 -e USERS="demo|demo-only-pw" -e ADDRESS=127.0.0.1 delfer/alpine-ftp-server`,
    `docker run -d -p 18080:80 -e AUTH_TYPE=Basic -e USERNAME=demo -e PASSWORD=demo-only-pw bytemark/webdav`,
    `docker run -d -p 15432:5432 -e POSTGRES_USER=demo -e POSTGRES_PASSWORD=demo-only-pw -e POSTGRES_DB=shop postgres:16-alpine`,
    `docker run -d -p 13306:3306 -e MYSQL_ROOT_PASSWORD=demo-only-pw -e MYSQL_DATABASE=shop -e MYSQL_USER=demo -e MYSQL_PASSWORD=demo-only-pw mysql:8.4`,
    `docker run -d -p 11433:1433 -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD='Demo-only-pw1!' mcr.microsoft.com/mssql/server:2022-latest`.
    The website tab is tested with a stand-in browser (headless has no native view); the self test opens a real WebView2.
  - `MatgateEndToEndTests` (opt-in): MatGate against a real Matgate – sign-in through its pages, library, writing back, RDP/VNC sessions through its
    relay and as sessions on Matgate into the test desktop. `MATGATE_E2E_MATGATE=<address>`, `MATGATE_E2E_MATGATE_USER`, `MATGATE_E2E_MATGATE_PASSWORD` (a test
    Matgate whose connections lead to the test desktop above, with the test passwords stored in Matgate, and whose user may create connections;
    `dotnet run --project external/Matgate/Matgate` with `MATGATE_DATA_DIR`,
    `MATGATE_ADMIN_USER/_PASSWORD`, `ASPNETCORE_URLS=http://127.0.0.1:18200` does).
  - `DeskEndToEndTests` (opt-in): the connection type Desk against a real Matgate and real agents in desk mode (`matgate-agent desk --server <address>` with
    `MATGATE_AGENT_SCREEN_TEST=1` and a console that answers y; a second one that answers n). `MATGATE_E2E_DESK`, `_DESK_USER`, `_DESK_PASSWORD`, `_HOST_ID`,
    `_HOST_PASSWORD`, optional `_DECLINE_ID`, `_DECLINE_PASSWORD`, `_SEND_INPUT=1` (only for a host in test mode). Matgate and agent are started natively (`dotnet`), no Docker.
  Tests never touch real data, the Keychain, the registry or LaunchAgents (`TestData`).
- **Snapshots:** `dotnet run --project src/MatGate -- --snapshot docs/images` draws every window headless (light, dark, 1x) from
  `SampleData` (Core: folders Büro, Kunden › Müller GmbH, Labor; credentials; RDP/VNC/SSH connections; a Matgate; for the snapshots also
  `CreateFilesWebDatabase`: an SMB share, a website, a database; `CreateDesk`: a desk server and a Desk connection) with pinned clock
  12.11.2026 14:32, version 1.0.0, computer ANNA-PC. A new page: add it to `Snapshot.cs` (and `FileNames`).
- `MatGate.exe --self-test <report>` checks the published (trimmed) program; CI runs it after every Windows publish.
- **The MatCloud contract** (`src/MatGate.Core/MatCloud/`) is a COPY: change it in MatCloud, copy it with
  `node ../MatCloud/tools/contract-copy.js src/MatGate.Core`.
- **MatDesktop** (`src/MatGate/MatDesktop/`) is a COPY from MatDesign (0.5.1): never edit it here.
  The macOS menu of the program is MatDesktop's (`DisableDefaultApplicationMenuItems = true` in the MacOSPlatformOptions of `Program.BuildAvaloniaApp` – not `UseMatAppMenu()`: Avalonia keeps only the last options of a type –, `MatAppMenu.Install` in `App.Initialize`):
  "Über MatGate" opens the About page, "Einstellungen …" (⌘,) the settings page – both bring the main window to the front first –, "MatGate beenden" (⌘Q) the end of the tray's "Beenden".
- **Mat.Remote** is Matgate's: change it in Matgate (`Mat.Remote/`), push there, then move the submodule
  (`cd external/Matgate && git fetch && git checkout <commit>`; commit the new pointer here). Its namespaces are `Matgate.Display.*`;
  the way in is `ScreenBackends.Create(target, host)`.
- Icons: `cd tools && npm install && node render-icons.js` renders `branding/*.svg` into `branding/png` and `src/MatGate/Assets`.
- `MATGATE_DATA_DIR=<folder>` runs an own instance with its own data.
- `scripts/package-macos.sh` builds `MatGate.app`, the update zip and the dmg.

## Map

```
external/Matgate        submodule: Matgate; MatGate uses only Mat.Remote.Contracts/ (Desk-API v1: DeskApi, DeskInfo, DeskOps, ScreenTiles) and Mat.Remote/ (RDP, VNC, sound, clipboard, H.264; ScreenLocal: monitors, drives,
                        files by path, IScreenMeter + TcpRoundTrip; Files/ RemoteFiles + FileOperations
                        for SFTP/FTP/SMB/WebDAV; Database/ DatabaseGateway for SQL Server/MySQL/PostgreSQL – no ASP.NET)
src/MatGate.Core       (no UI) models, business layer (static classes), infrastructure
  MatCloud/             COPY of MatCloud's contract 1.8.0 (CloudApps.Gate, general sync, sign-in, CloudHandoff)
  Models/               DeskAccount (a desk server of this computer: Desk-API v1, its features as last asked - CanViewOnly -, token in the vault), Library (RemoteFolder, RemoteConnection (+ SessionOnMatgate, DeskAccountId, DeskServerUrl, DeskViewOnly, Url, RootPath, Database), StoredCredential, ConnectionProtocol
                        + ConnectionKind/ConnectionKinds (Screen, Terminal, Files, Web, Database; Matgate's names), ConnectVia, SessionQuality,
                        LibraryData + Tombstone + SyncMark, ConnectionQuery, PagedList), AppSettings (MatgateAccount, CloudSettings; the main window WindowX / WindowY / WindowWidth / WindowHeight / WindowMode – MatDesktop's MatWindowPlacement, only SettingsService.Remember writes it), MatgateLibrary
                        (+ MatgateConnectionDraft),
                        InstallerConfig, BusinessException
  Business/             LibraryService (folders + connections: checks, normalising per protocol, search/filter/sort/pages, tombstones,
                        Changed; Tree: the rows of the tree of the menu - own folders and connections, then every signed-in
                        Matgate with the folders and connections of its library copy, nothing taken over), CredentialService (the vault: passwords via TokenStore, never synced), SessionTargets (connection →
                        Mat.Remote ScreenTarget; BackendAsync: engine or MatgateScreen), SshKeys (the private key of SSH/SFTP: a key file or a pasted key in the vault under an id made from the connection's, read as Matgate reads it - SshLogin; never synced, exported or on a command line), SshSession (SSH.NET: sign-in with password / key file / keyboard-interactive, pasted key / host keys via SshHostKeys + known_hosts.json, shell
                        "xterm-256color", through the relay "über Matgate"), SessionDisplay (RDP: the monitors of this computer
                        - "one", "all", "1,3" or the settings' default - and its folders as drives; never for VNC or a session on Matgate),
                        FileSession (RemoteFiles + FileOperations with MatGate's login, über
                        Matgate through the relay: DialHost/DialPort), DatabaseSession (DatabaseGateway with MatGate's login), QueryHistory
                        (query-history.json), WebSites (data folder per connection, Basic / Proxmox sign-in) + WebRelayProxy (127.0.0.1
                        proxy: the site through the relay, the rest direct), SshLauncher (the system terminal when the settings say so, no password on a command line), TransferService
                        (*.thixgate.json without passwords, *.rdp; a Desk connection of another computer is not imported without its account), AppSignIn (the browser sign-in with PKCE of both MatgateService and DeskServers), DeskServers (the desk accounts: /app/api/desk/info, sign-in as `client_id=matdesk` - the Desk-API takes no other app's token -, token in the vault; policy DisableMatgate covers it), MatgateService (accounts, /health, browser sign-in to /app/authorize,
                        library copy, take-over, writing back /app/api/connections), MatgateRelay (127.0.0.1 port → WebSocket
                        /app/api/relay/<id>), MatgateScreen (IScreenBackend of a session on Matgate: /app/api/screen/<id>, screen.tiles
                        = BGRX in zlib, acknowledged; keys as screen.input; screen.auth answered to Matgate); MatgateScreen.Desk.cs: its DESK MODE for a Desk connection, /app/api/desk/<id>/screen?picture=tiles - the same wire and tiles (ScreenTiles.Unpack of Mat.Remote.Contracts) plus the handshake desk.hello / desk.auth / desk.password / desk.accepted / desk.denied (DeskPhase, DeskScreenCallbacks, DeskDeniedException); no sound, clipboard, resize or quality there (plan step 9.2, the other computer shows its own size; the session view offers none of them and the full-screen menu neither "Anzeige" nor sound; Strg+Alt+Entf yes); the password question closes when the session ends; the MODES (step 10): the hello names "view" or "control" when the server lists `viewmode` (an account saved before the features were kept is asked again when "Nur ansehen" matters; a server without it refuses "Nur ansehen" before connecting), the mode that counts is `desk.accepted.mode` / `desk.mode` (never more than asked: control only as "granted"), in view nothing reaches the other computer (Input, Strg+Alt+Entf, clipboard dropped here - the host and the server drop it too), `RequestControl()` sends `desk.requestControl` once until answered, `DeskScreenCallbacks.ModeChanged`, `ModeText` the words of each reason, `view_unsupported` = the host cannot be watched only; CloudSyncService (sign-in,
                        loop push → pull → long poll) - Syncs/SetParts: what goes through the cloud (CloudSettings.SyncLibrary, SyncCredentials; switched on again: LastRevision 0, catch up) + CloudSyncItems (collections folders/connections/credentials), SettingsService,
                        AccessPolicy, AutostartService, InstallService, InstallerOptions, UpdateService (after an update asked for in the window it comes back with the window: a marker, TakeShowWindowAfterUpdate), MacAppBundle, SampleData
  Terminal/             TerminalBuffer (the xterm emulator: cells, colours, scroll regions, alternate screen, scrollback, replies; no UI), TerminalPalette
  Infrastructure/       LibraryStore (library.json + vault.json, atomic writes, the cloud's pending rows), MatgateStore (matgate/<account>.json), KnownHostsStore (known_hosts.json),
                        LoopbackCallback (the browser comes back to 127.0.0.1), SettingsStore, TokenStore
                        (DPAPI / Keychain, per SecretKind: Cloud, Vault, Matgate, Desk), CloudClient, AppPaths, AppInfo, AppClock, Log,
                        ProblemReports
  Platform/             WindowActivation, Windows/ShellLink, Windows/EnvironmentChange
src/MatGate            (Avalonia app)
  App / Program         start-up, setup mode, single instance, tray, cloud sync; the end closes the sessions
  MainWindow            starts where it was (MatWindow.RestorePlacement: off the screens connected now centred in its default size, maximised or full screen again
                        on the screen where it was – else the primary one – with normal bounds that fit; PlacementChanged → SettingsService.Remember);
                        MatTitleBar (open sessions in the middle), the menu LibraryNav (in place of MatNav): the library as a tree with
                        Alle Verbindungen (a folder shows its connections), below Zugangsdaten, Matgate, Desk | Einstellungen; foot: cloud state,
                        version = About; width at a splitter (remembered), folded a rail. Maximized, its content keeps OffScreenMargin away from the edges (else Windows cuts off the caption buttons and the status bar). Forms on top with a back stack (Zurück/Esc).
                        Ctrl/Cmd+1…5 (2: the folder page), +, , +N, +F, +B
  Pages/                ConnectionsPage + ConnectionForm (Allgemein | Anmeldung | Anzeige | Gateway | Notizen), FolderPages (list + form),
                        CredentialPages (list + form with Verwendung), MatgatePages (list + form: Allgemein | Verbindungen), DeskPages (the desk servers: list + form, sign-in in the browser),
                        MatgateConnectionForm (a connection IN Matgate: create/change/delete as Matgate allows), SettingsPage (Allgemein | Sitzungen |
                        ThixCloud | Updates | Erweitert), AboutPage
  Sessions/             TerminalView (draws a TerminalBuffer, keys via TerminalKeys, selection, clipboard, mouse reports) for SSH in a SessionView;
                        ISessionPanel for the rest: FilesView (the file manager), DatabaseView (explorer - its width at a splitter, remembered; the right mouse button as in Management Studio: Oberste 100 Zeilen auswählen = DatabaseSession.SelectTop, run at once - + QueryDocument, RowsDocument,
                        DesignDocument; ResultGrids = Avalonia's DataGrid), WebPanel (IBrowser: WebView2Browser on Windows - package
                        Microsoft.Web.WebView2, core only, BuiltInComInteropSupport; WebKitBrowser on macOS through the Objective-C runtime);
                        SessionView (IScreenHost of Mat.Remote and ISshHost: draws the engine's picture into a WriteableBitmap on demand, pointer,
                        keys - numbers as doubles, EngineJson -, sign-in dialog; the bar above: the name gives way (…), the way stays whole, the buttons an ActionBar (only icons when short); partial: .Clipboard both ways with text, pictures and files - Ctrl+V syncs first and lets the engine paste, text before a picture; a session on Matgate: text both ways,
                        .Status the status bar below as in Matgate's web app (chips, spark, details with StatusGraph, the numbers in
                        the picture); über Matgate the latency in two legs - to Matgate (relay or socket) and Matgate → host (MatgateRelay.HostRoundTripAsync, screen.stats hostRtt), .Display "Anzeige" (size, quality - live über Matgate, else at the next connect -, sound) and
                        the way it goes, .FullScreen the connection bar as in Microsoft's Windows App (flush at the top edge,
                        menu + name + Minimieren/Vollbild beenden/Trennen; hidden until the pointer rests at the edge or touches the grip - the pointer is followed in the whole window, the bar stays while it is on or just below it - or always); AudioPlayer plays the sound:
                        waveOut on Windows, AudioQueue on macOS); SessionView.Desk: a Desk session's states ("Verbinde", "Kennwort", "Warte auf Bestätigung am anderen PC", "Abgelehnt") - the viewer is the same - plus the badge of the mode ("Nur ansehen" amber, "Steuern" green), the direction ("Sie sehen / Sie steuern <Name>" in the bar, tab tooltip and window title), "Steuerung anfordern", the notice at the bottom of the picture for the answers, "Stattdessen steuern" after `view_unsupported`; SessionMessages (the engine's English errors in German), the message and "Neu verbinden" as a card in the middle of the picture; SessionHub (where a session is: a tab right of the menu (default, like Royal TS) or a
                        SessionWindow; Abdocken/Andocken moves it without ending it - the window it leaves lays out first, else Avalonia throws "wrong LayoutManager"; full screen = a window, from a tab back into its tab when it ends; minimized it stays full screen and comes back so - on Windows minimized natively (Avalonia leaves full screen first) and put on its monitor again (WindowActivation.Minimize/Place); over several monitors = a
                        frameless window spanning them in pixels, again when the scaling changes, the bar in the middle of the main monitor; one chosen monitor = the system's full screen on it; SessionWindow.Span), KeyMap (PhysicalKey → scancode for RDP, keysym for VNC), SessionLauncher, NullScreenHost
  Controls/             ONE code base per control: LibraryNav (the menu) + ConnectionTree (the library as folders and connections, LibraryService.Tree),
                        ListLayout<T> (THE list page), EditLayout (THE create/update page), ListToolbar,
                        Pager, ActionBar, FormFields, FormErrors, InfoBar, IconLabel, StatePill/EmptyState, DataTable, Formats, Protocols
  Dialogs/ Setup/ Tray/ ConfirmDialog, PromptDialog, SignInDialog, PasswordDialog (the session password of another computer, Desk), ProblemReportDialog; MatGateSetup (Windows); TrayIcon (favourites + recent to connect)
tests/MatGate.Tests    core, sync, platform
tests/MatGate.UiTests  the UI headless, the end-to-end sessions (opt-in)
```

## Conventions

- **Microsoft C# coding conventions**, file-scoped namespaces, `_camelCase` fields, human-readable names, early returns, no needless nesting.
- **Business layer = static classes.** The UI never touches LibraryStore, files, registry or HTTP; validation **and permission checks**
  (AccessPolicy: LockConfiguration, DisableCloud, DisableUpdates, DisableMatgate, DisableSavedPasswords) live in the business layer.
  Errors are `BusinessException(message, field)`; forms show them at the field (`EditLayout.Run`).
- **Secrets:** a password (and a pasted SSH key, SshKeys) lives only in the vault (TokenStore: Windows DPAPI value in vault.json, macOS Keychain; kinds Cloud, Vault, Matgate, Desk). Never in library.json,
  an export, the cloud, a log or a command line. The cloud gets `HasPassword = false`; "is a password here" is per computer.
- **Sync rules:** general sync of MatCloud, app `gate`; last writer wins by UpdateDate; deletions are tombstones until the cloud has them;
  "last used" stays per computer; a Matgate account is per computer (unknown here → the connection goes direct). "Über Matgate" names
  the account AND the connection in that Matgate (`MatgateConnectionId`): the relay opens only host and port of a Matgate connection.
  The Matgate token and library copy never sync; Matgate never gets a password from MatGate (writing back sends what a connection is;
  a session on Matgate signs in with Matgate's login - only what the user types when Matgate asks goes there, and is not kept here).
  A desk account is per computer too: a Desk connection carries the account id AND the server address (DeskServerUrl), and finds this computer's account by the address (DeskServers.Resolve; the cloud, import and opening all use it; one that has no account here says so when opened and can still be edited); the session password of another computer
  is typed per session, checked by that computer, never kept here; the person at the other computer is always asked.
- **Engine:** never fork Mat.Remote here – a change goes to Matgate first ("Matgate first") and arrives by moving the submodule.
- **UI rules (the owner's):** CRUD = list page (`ListLayout`) + create/update page with delete (`EditLayout`); toolbar above lists
  (search, filter, sort); pager below the list; actions below, left-aligned, positive to negative, delete with a gap; the right mouse button on a list row offers the same actions as a menu (ActionBar.ServeAsMenuOf); buttons in one row
  (Speichern, …, Zurück … Löschen); icons where they help; reusable controls in Controls/ (several on one page work: no static state);
  hide what does not apply (domain only for RDP, key file only for SSH, display tab not for SSH); tabs for areas of one item; cards keep
  their distance; About from the version bottom left; the menu IS the library as a tree (LibraryNav; MatNav is not used); an ActionBar that does not fit shows
  the icons of its buttons (after the first) before it wraps. Colours only from MatDesktop's theme; MatGate's accent is `#0A7D57` (the colour of its icon, Matthix.Apps docs/ICONS.md).
- **Platforms:** one code base; differences behind `OperatingSystem.IsWindows()/IsMacOS()`. macOS cannot be checked from Windows: CI
  builds and tests it.
- Edit text files with the editor tools (UTF-8): Windows PowerShell 5.1 `Get-Content`/`Set-Content` double-encode umlauts.

## Versioning, branches, CI

- `Directory.Build.props` holds major/minor. CI sets `Channel`, `BuildNumber` (GitHub run number), `BuildDate`: release
  `0.1.42-20261126` (main), nightly `nightly-43-20261126` (dev), local `local-20261126` (everything else).
- Branches: `main` = release, `dev` = nightly. **Commits are authored by Matthias Schmoldt only – no co-author trailers, no other
  names (also not in branch names), no "generated with" lines.**
- `.github/workflows/desktop.yml` (every branch; publishing only main/dev): checkout with submodules; Windows (`dotnet test`, publish
  win-x64 single file, self test, `MatGateSetup.exe`), macOS (test, publish osx-arm64/osx-x64, `scripts/package-macos.sh`), publish
  (manifest `matgate-update.json` with the packages that were built; rolling releases `release-channel` / `nightly-channel`; main also
  `v<version>`). `publish` needs only a green Windows job.
