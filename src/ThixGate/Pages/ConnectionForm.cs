using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using ThixGate.Controls;
using ThixGate.Core.Business;
using ThixGate.Core.Models;
using ThixGate.Dialogs;
using ThixGate.Sessions;

namespace ThixGate.Pages;

/// <summary>
/// Create / update a connection. Tabs: Allgemein (name, protocol, address, port, folder, favourite) | Anmeldung (saved credentials or
/// own user, domain for RDP, key file or pasted key for SSH) | Anzeige (RDP/VNC: quality, resolution, keyboard, certificate) | Gateway (direct or
/// through a Matgate) | Notizen. Fields that do not apply to the protocol are hidden. Buttons: Speichern, Verbinden, Zurück … Löschen.
/// </summary>
public sealed class ConnectionForm : UserControl
{
    public static readonly IReadOnlyList<(uint Id, string Name)> KeyboardLayouts =
    [
        (0x407, "Deutsch"), (0x807, "Deutsch (Schweiz)"), (0xC07, "Deutsch (Österreich)"), (0x409, "Englisch (USA)"),
        (0x809, "Englisch (Großbritannien)"), (0x40C, "Französisch"), (0x410, "Italienisch"), (0x40A, "Spanisch"), (0x413, "Niederländisch"),
    ];

    private static readonly string[] Qualities = ["Flüssig (60 Bilder/s)", "Mittel (30 Bilder/s)", "Wenig Daten (20 Bilder/s)", "Schnellste Reaktion (weniger Farben)"];

    private readonly EditLayout _layout = new();
    private readonly TextBox _name = new();
    private readonly ComboBox _protocol = new() { ItemsSource = Protocols.Names, MinWidth = 260 };
    private readonly TextBox _host = new() { Watermark = "server.example.com oder 192.168.1.10" };
    private readonly TextBox _deskId = new() { Watermark = "123 456 789", Width = 200, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
    private readonly ComboBox _deskAccount = new() { MinWidth = 320 };
    private readonly MatDesktop.MatFormField _deskIdField;
    private readonly MatDesktop.MatFormField _deskAccountField;
    private readonly ComboBox _deskMode = new() { ItemsSource = new[] { "Steuern", "Nur ansehen" }, MinWidth = 320 };
    private readonly MatDesktop.MatFormField _deskModeField;
    private readonly TabItem _signInTab;
    private readonly TabItem _gatewayTab;
    private IReadOnlyList<DeskAccount> _deskAccounts = [];
    private readonly TextBox _port = new() { Width = 140 };
    private readonly ComboBox _folder = new() { MinWidth = 320 };
    private readonly ToggleSwitch _favorite = new() { OnContent = "", OffContent = "" };
    private readonly ComboBox _credential = new() { MinWidth = 320 };
    private readonly TextBox _user = new();
    private readonly TextBox _domain = new();
    private readonly TextBox _keyFile = new() { Watermark = "~/.ssh/id_ed25519" };
    private readonly TextBox _keyText = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.NoWrap, MinHeight = 110, MaxHeight = 220, FontFamily = new Avalonia.Media.FontFamily("Cascadia Mono, Consolas, Menlo, monospace"), FontSize = 12 };
    private readonly CheckBox _removeKey = new() { Content = "Gespeicherten Schlüssel entfernen" };
    private readonly TextBox _url = new() { Watermark = "https://intranet.example.com" };
    private readonly TextBox _rootPath = new() { Watermark = "/home/anna oder freigabe/ordner" };
    private readonly TextBox _database = new() { Watermark = "Leer: alle, die der Benutzer sehen darf" };
    private readonly MatDesktop.MatFormField _urlField;
    private readonly MatDesktop.MatFormField _rootField;
    private readonly MatDesktop.MatFormField _databaseField;
    private readonly Control _addressRow;
    private readonly Control _generalCertificateRow;
    private readonly ToggleSwitch _generalCertificate = new() { OnContent = "", OffContent = "" };
    private readonly Button _browseKey = Ui.Button("folder-open", "Durchsuchen …");
    private readonly ComboBox _quality = new() { ItemsSource = Qualities, MinWidth = 320 };
    private readonly TextBox _resolution = new() { Watermark = "auto, native oder 1920x1080", Width = 260 };
    private readonly ComboBox _keyboard = new() { ItemsSource = KeyboardLayouts.Select(layout => layout.Name).ToList(), MinWidth = 260 };
    private readonly ToggleSwitch _ignoreCertificate = new() { OnContent = "", OffContent = "" };
    private readonly ComboBox _via = new() { MinWidth = 320 };
    private readonly ComboBox _matgateConnection = new() { MinWidth = 320 };
    private readonly ToggleSwitch _sessionOnMatgate = new() { OnContent = "", OffContent = "" };
    private readonly Control _sessionOnMatgateRow;
    private readonly TextBox _notes = new() { AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, MinHeight = 140 };
    private readonly TextBox _tags = new() { Watermark = "z. B. Kunde, Produktion" };
    private readonly Button _connect = Ui.Button("play", "Verbinden");
    private readonly MatDesktop.MatFormField _domainField;
    private readonly MatDesktop.MatFormField _userField;
    private readonly MatDesktop.MatFormField _keyField;
    private readonly MatDesktop.MatFormField _keyTextField;
    private readonly MatDesktop.MatFormField _matgateField;
    private readonly TabItem _displayTab;
    private readonly Control _keyboardRow;
    private readonly Control _certificateRow;
    private readonly ComboBox _monitorMode = new() { MinWidth = 320, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, ItemsSource = new[] { "Wie in den Einstellungen", "Ein Monitor (das Fenster)", "Alle Monitore", "Ausgewählte Monitore" } };
    private readonly StackPanel _monitorChoices = new() { Spacing = 6, Margin = new Avalonia.Thickness(0, 8, 0, 0) };
    private readonly Control _monitorRow;
    private readonly ComboBox _driveMode = new() { MinWidth = 320, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, ItemsSource = new[] { "Keine", "Alle Laufwerke dieses Computers", "Bestimmte Ordner" } };
    private readonly TextBox _driveFolders = new() { AcceptsReturn = true, MinHeight = 80, MaxWidth = 640, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, MinWidth = 520, Watermark = "Ein Ordner je Zeile", Margin = new Avalonia.Thickness(0, 8, 0, 0) };
    private readonly Button _addFolder = Ui.Button("folder-open", "Ordner hinzufügen …");
    private readonly Control _driveRow;
    private readonly List<CheckBox> _monitorChecks = [];
    private readonly ToggleSwitch _playSound = new() { OnContent = "", OffContent = "" };
    private readonly Control _soundRow;
    private IReadOnlyList<RemoteFolder> _folders = [];
    private IReadOnlyList<StoredCredential> _credentials = [];
    private IReadOnlyList<MatgateAccount> _accounts = [];
    private IReadOnlyList<MatgateConnectionItem> _matgateItems = [];
    private Guid? _matgateKeep;
    private RemoteConnection? _existing;
    private Guid? _newFolder;

    public ConnectionForm()
    {
        var fields = _layout.Fields;
        AutomationProperties.SetName(_name, "Name");
        AutomationProperties.SetName(_host, "Adresse");
        AutomationProperties.SetName(_port, "Port");
        AutomationProperties.SetName(_deskId, "Desk-ID");
        AutomationProperties.SetName(_deskAccount, "Desk-Konto");
        AutomationProperties.SetName(_deskMode, "Modus der Desk-Verbindung");
        _protocol.SelectionChanged += (_, _) => ApplyProtocol();
        _credential.SelectionChanged += (_, _) => ApplyProtocol();
        _via.SelectionChanged += (_, _) => ApplyGateway();
        _browseKey.Click += async (_, _) => await BrowseKeyAsync();

        var general = _layout.AddTab("Allgemein");
        var signIn = _signInTab = _layout.AddTab("Anmeldung");
        _displayTab = _layout.AddTab("Anzeige");
        var gateway = _gatewayTab = _layout.AddTab("Gateway");
        var notes = _layout.AddTab("Notizen");

        _userField = fields.Add(nameof(RemoteConnection.UserName), "Benutzername", _user, tab: signIn);
        _domainField = fields.Add(nameof(RemoteConnection.Domain), "Domäne", _domain, "Leer bei lokalen Konten; sonst z. B. FIRMA.", signIn);
        _keyField = fields.Add(nameof(RemoteConnection.KeyFile), "Schlüsseldatei", new DockPanel { Children = { Ui.Docked(_browseKey, Dock.Right), _keyFile } },
            "Eine Datei dieses Computers mit dem privaten Schlüssel (optional).", signIn);
        AutomationProperties.SetName(_keyText, "SSH-Schlüssel");
        _keyTextField = fields.Add(SshKeys.Field, "SSH-Schlüssel", new StackPanel { Spacing = 8, Children = { _keyText, _removeKey } },
            "Oder den privaten Schlüssel hier einfügen (OpenSSH, PEM oder PuTTY, optional). Er bleibt geschützt auf diesem Computer und geht nie in die Cloud. Ist er verschlüsselt, ist das Passwort seine Passphrase.", signIn);
        _keyboardRow = FormFields.Row("Tastatur", "Das Tastaturlayout, das der Server für diese Sitzung annimmt.", _keyboard);
        AutomationProperties.SetName(_url, "Adresse der Website");
        AutomationProperties.SetName(_rootPath, "Startordner");
        AutomationProperties.SetName(_database, "Datenbank");
        _urlField = fields.Add(nameof(RemoteConnection.Url), "Adresse der Website", _url, "Ohne http(s):// nimmt MatGate https.", general);
        _rootField = fields.Add(nameof(RemoteConnection.RootPath), "Startordner", _rootPath, "Der Ordner, in dem die Verbindung beginnt und den sie nicht verlässt (SMB: Freigabe/Ordner; leer: ganz oben).", general);
        _databaseField = fields.Add(nameof(RemoteConnection.Database), "Datenbank", _database, tab: general);
        // A switch among fields: no line below, the room a field leaves before the next one.
        _generalCertificateRow = FormFields.SwitchRow("Zertifikat nicht prüfen", "Für Server mit selbst ausgestelltem Zertifikat (SQL Server: TrustServerCertificate).", _generalCertificate, isLast: true);
        _generalCertificateRow.Margin = new Avalonia.Thickness(0, 0, 0, 14);
        _generalCertificate.IsCheckedChanged += (_, _) => _ignoreCertificate.IsChecked = _generalCertificate.IsChecked;
        _ignoreCertificate.IsCheckedChanged += (_, _) => _generalCertificate.IsChecked = _ignoreCertificate.IsChecked;
        _certificateRow = FormFields.SwitchRow("Zertifikat nicht prüfen", "Die meisten Server haben ein selbst ausgestelltes Zertifikat.", _ignoreCertificate, isLast: true);
        AutomationProperties.SetName(_monitorMode, "Monitore");
        AutomationProperties.SetName(_driveMode, "Laufwerke");
        AutomationProperties.SetName(_driveFolders, "Freigegebene Ordner");
        _monitorMode.SelectionChanged += (_, _) => _monitorChoices.IsVisible = _monitorMode.SelectedIndex == 3;
        _driveMode.SelectionChanged += (_, _) => _driveFolders.IsVisible = _addFolder.IsVisible = _driveMode.SelectedIndex == 2;
        _addFolder.Click += async (_, _) => await AddFolderAsync();
        _monitorRow = fields.Add(nameof(RemoteConnection.Monitors), "Monitore", new StackPanel { Children = { _monitorMode, _monitorChoices } },
            "Mehrere Monitore: die Sitzung im Vollbild über alle gewählten; ein gewählter Monitor allein: Vollbild auf ihm. Nicht bei einer Sitzung auf dem MatGate-Server.", _displayTab);
        AutomationProperties.SetName(_playSound, "Ton abspielen");
        _soundRow = FormFields.SwitchRow("Ton abspielen", "Der Ton des Remote-Desktops kommt aus den Lautsprechern dieses Computers; in der Sitzung lässt er sich ein- und ausschalten.", _playSound);
        _driveRow = fields.Add(nameof(RemoteConnection.Drives), "Laufwerke",
            new StackPanel { Children = { _driveMode, _driveFolders, new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Margin = new Avalonia.Thickness(0, 8, 0, 0), Children = { _addFolder } } } },
            "Ordner dieses Computers erscheinen im Explorer des Remote-PCs („… auf " + ThixGate.Core.Infrastructure.AppInfo.MachineName + "“); ein Ordner, den es auf einem anderen Computer nicht gibt, fehlt dort. Nicht bei einer Sitzung auf dem MatGate-Server.", _displayTab);

        EditLayout.ColumnOf(general).Children.AddRange(
        [
            fields.Add(nameof(RemoteConnection.Name), "Name", _name, "So erscheint die Verbindung in der Liste.", general),
            fields.Add(nameof(RemoteConnection.Protocol), "Protokoll", _protocol, tab: general),
            _addressRow = FormFields.AddressAndPort(
                fields.Add(nameof(RemoteConnection.Host), "Adresse", _host, "Rechnername oder IP-Adresse", general),
                fields.Add(nameof(RemoteConnection.Port), "Port", _port, "Leer: Standard", general)),
            _deskIdField = fields.Add("DeskId", "Desk-ID", _deskId, "Die neun Ziffern, die der andere PC anzeigt (oder die ein Gerät auf dem Server hat).", general),
            _deskAccountField = fields.Add(nameof(RemoteConnection.DeskAccountId), "Konto", _deskAccount, "Der Desk-Server (MatGate-Server oder MatDesk), bei dem diese Desk-ID liegt. Konten unter „Desk“.", general),
            _deskModeField = fields.Add(nameof(RemoteConnection.DeskViewOnly), "Modus", _deskMode,
                "Steuern: Maus und Tastatur gehen an den anderen PC. Nur ansehen: du siehst zu, nichts erreicht den PC – in der Sitzung kannst du die Steuerung anfordern (die Person dort muss zustimmen).", general),
            _urlField,
            _rootField,
            _databaseField,
            _generalCertificateRow,
            fields.Add(nameof(RemoteConnection.FolderId), "Ordner", _folder, tab: general),
            FormFields.SwitchRow("Favorit", "Favoriten lassen sich in der Liste herausfiltern.", _favorite, isLast: true),
        ]);
        EditLayout.ColumnOf(signIn).Children.AddRange(
        [
            fields.Add(nameof(RemoteConnection.CredentialId), "Zugangsdaten", _credential,
                "Gespeicherte Zugangsdaten gelten für viele Verbindungen. Ohne: Benutzer hier, das Passwort fragt die App beim Verbinden.", signIn),
            _userField,
            _domainField,
            _keyField,
            _keyTextField,
        ]);
        EditLayout.ColumnOf(_displayTab).Children.AddRange(
        [
            fields.Add(nameof(RemoteConnection.Quality), "Bildqualität", _quality, "Die Stufen der Engine des MatGate-Servers.", _displayTab),
            fields.Add(nameof(RemoteConnection.Resolution), "Auflösung", _resolution, "auto: folgt dem Fenster · native: wie der Server sie hat · oder feste Größe", _displayTab),
            _monitorRow,
            _driveRow,
            _soundRow,
            _keyboardRow,
            _certificateRow,
        ]);
        _matgateField = fields.Add(nameof(RemoteConnection.MatgateConnectionId), "Verbindung auf dem MatGate-Server", _matgateConnection,
            "Der MatGate-Server verbindet mit Adresse und Port seiner Verbindung (auch durch seinen Tunnel); Benutzer und Passwort kommen von hier.", gateway);
        _sessionOnMatgateRow = FormFields.SwitchRow("Sitzung auf dem MatGate-Server",
            "Der MatGate-Server selbst verbindet sich – mit der Anmeldung, die dort gespeichert ist – und schickt das Bild hierher. Für Verbindungen, deren Passwort nur der Server kennt oder die du nur ansehen darfst.",
            _sessionOnMatgate, isLast: true);
        _matgateConnection.SelectionChanged += (_, _) => ApplyWatchOnly();
        EditLayout.ColumnOf(gateway).Children.AddRange(
        [
            fields.Add(nameof(RemoteConnection.MatgateAccountId), "Verbinden über", _via,
                "Direkt von diesem Computer – oder über einen MatGate-Server, wenn das Ziel nur von dort erreichbar ist (die Server unter „MatGate-Server“).", gateway),
            _matgateField,
            _sessionOnMatgateRow,
        ]);
        EditLayout.ColumnOf(notes).Children.AddRange(
        [
            fields.Add(nameof(RemoteConnection.Notes), "Notiz", _notes, tab: notes),
            fields.Add(nameof(RemoteConnection.Tags), "Schlagwörter", _tags, "Durch Komma getrennt; die Suche findet sie.", notes),
        ]);

        _layout.Extra.Children.Add(_connect);
        _layout.Save.Click += (_, _) =>
        {
            if (TrySave() is { } saved)
            {
                Leave($"„{saved.Name}“ wurde gespeichert.");
            }
        };
        _connect.Click += async (_, _) =>
        {
            if (TrySave() is { } saved)
            {
                try
                {
                    await SessionLauncher.OpenAsync(saved, Ui.WindowOf(this));
                }
                catch (BusinessException exception)
                {
                    _layout.Message.Show(exception.Message, InfoSeverity.Error);
                }
            }
        };
        _layout.Back.Click += (_, _) => Leave(null);
        _layout.Delete.Click += async (_, _) =>
        {
            if (_existing is { } connection && await DeleteAsync(this, connection, _layout.Message.Show))
            {
                Leave($"„{connection.Name}“ wurde gelöscht.");
            }
        };
        Content = _layout;
    }

    /// <summary>Called when the form is left (the message for the list, null: nothing to say).</summary>
    public Action<string?>? Closed { get; set; }

    public EditLayout Layout => _layout;

    public TextBox NameBox => _name;

    public TextBox HostBox => _host;

    public ComboBox ProtocolChoice => _protocol;

    public TextBox DeskIdBox => _deskId;

    public ComboBox DeskAccountChoice => _deskAccount;

    /// <summary>"Steuern" or "Nur ansehen" of a Desk connection (tests).</summary>
    public ComboBox DeskModeChoice => _deskMode;

    public Control AddressRow => _addressRow;

    public ComboBox FolderChoice => _folder;

    public TabItem DisplayTab => _displayTab;

    public MatDesktop.MatFormField DomainField => _domainField;

    public MatDesktop.MatFormField KeyFileField => _keyField;

    /// <summary>Shows a connection (null: a new one, in <paramref name="folderId"/>).</summary>
    public void Load(Guid? connectionId, Guid? folderId = null)
    {
        _layout.Reset();
        _existing = connectionId is { } id ? LibraryService.FindConnection(id) : null;
        _newFolder = folderId;
        var connection = _existing ?? new RemoteConnection { FolderId = folderId };
        var locked = AccessPolicy.IsConfigurationLocked;

        _folders = [.. LibraryService.Folders().OrderBy(folder => LibraryService.FolderPath(folder.Id), StringComparer.CurrentCultureIgnoreCase)];
        _folder.ItemsSource = new[] { "Kein Ordner" }.Concat(_folders.Select(folder => LibraryService.FolderPath(folder.Id))).ToList();
        _credentials = CredentialService.List();
        _credential.ItemsSource = new[] { "Keine – Benutzer hier angeben" }.Concat(_credentials.Select(credential =>
            $"{credential.Name} ({(credential.Domain.Length > 0 ? credential.Domain + "\\" : "")}{credential.UserName})")).ToList();
        _accounts = AccessPolicy.IsMatgateDisabled ? [] : MatgateService.Accounts();
        _via.ItemsSource = new[] { "Direkt" }.Concat(_accounts.Select(account => $"MatGate-Server „{account.Name}“")).ToList();
        _deskAccounts = AccessPolicy.IsMatgateDisabled ? [] : DeskServers.Accounts();
        _deskAccount.ItemsSource = _deskAccounts.Select(account => $"{account.Name} ({DeskServers.DisplayKind(account.Kind)})").ToList();

        _name.Text = connection.Name;
        _protocol.SelectedIndex = (int)connection.Protocol;
        _host.Text = connection.Protocol.IsDesk() ? "" : connection.Host;
        _deskId.Text = connection.Protocol.IsDesk() ? Mat.Remote.Contracts.Desk.DeskApi.FormatId(connection.Host) : "";
        _deskAccount.SelectedIndex = connection.DeskAccountId is not null || connection.DeskServerUrl.Length > 0
            ? _deskAccounts.ToList().FindIndex(item => item.Id == DeskServers.Resolve(connection.DeskAccountId, connection.DeskServerUrl)?.Id)
            : _deskAccounts.Count == 1 ? 0 : -1;
        _deskMode.SelectedIndex = connection.DeskViewOnly ? 1 : 0;
        _port.Text = connection.Port > 0 ? connection.Port.ToString(CultureInfo.InvariantCulture) : "";
        _folder.SelectedIndex = connection.FolderId is { } folder ? _folders.ToList().FindIndex(item => item.Id == folder) + 1 : 0;
        _favorite.IsChecked = connection.IsFavorite;
        _credential.SelectedIndex = connection.CredentialId is { } credentialId ? _credentials.ToList().FindIndex(item => item.Id == credentialId) + 1 : 0;
        _user.Text = connection.UserName;
        _domain.Text = connection.Domain;
        _keyFile.Text = connection.KeyFile;
        var keyStored = _existing is not null && SshKeys.IsStored(_existing.Id);
        _keyText.Text = "";
        _keyText.Watermark = keyStored ? "Gespeichert – leer lassen, um ihn zu behalten" : "-----BEGIN OPENSSH PRIVATE KEY----- …";
        _removeKey.IsChecked = false;
        _removeKey.IsVisible = keyStored;
        _url.Text = connection.Url;
        _rootPath.Text = connection.RootPath;
        _database.Text = connection.Database;
        _quality.SelectedIndex = (int)connection.Quality;
        _resolution.Text = connection.Resolution;
        _keyboard.SelectedIndex = Math.Max(0, KeyboardLayouts.ToList().FindIndex(layout => layout.Id == connection.KeyboardLayout));
        LoadMonitors(connection.Monitors);
        _playSound.IsChecked = connection.PlaySound;
        _driveMode.SelectedIndex = connection.Drives.Trim() == "*" ? 1 : connection.Drives.Trim().Length > 0 ? 2 : 0;
        _driveFolders.Text = connection.Drives.Trim() == "*" ? "" : connection.Drives;
        _ignoreCertificate.IsChecked = connection.IgnoreCertificate;
        _generalCertificate.IsChecked = connection.IgnoreCertificate;
        _via.SelectedIndex = connection.Via == ConnectVia.Matgate && connection.MatgateAccountId is { } account
            ? Math.Max(0, _accounts.ToList().FindIndex(item => item.Id == account) + 1)
            : 0;
        _matgateKeep = connection.MatgateConnectionId;
        _matgateConnection.SelectedIndex = -1;
        _matgateItems = [];
        _sessionOnMatgate.IsChecked = connection.SessionOnMatgate;
        ApplyGateway();
        _notes.Text = connection.Notes;
        _tags.Text = connection.Tags;

        var (protocolName, icon) = Protocols.Of(connection.Protocol);
        _layout.SetHead(icon, _existing?.Name ?? "Neue Verbindung",
            _existing is null ? "Remote Desktop, VNC, SSH, Dateien, Website, Datenbank oder Desk (Fernwartung)" : $"{protocolName} · {Protocols.Address(connection)}");
        _layout.Delete.IsVisible = _existing is not null;
        _layout.Save.IsEnabled = _layout.Delete.IsEnabled = !locked;
        ApplyProtocol();
        if (locked)
        {
            _layout.Message.Show(ListLayout<RemoteConnection>.LockedNote("Verbindungen"), InfoSeverity.Info);
        }
    }

    /// <summary>Asks, then deletes a connection; false when the user said no or it failed.</summary>
    public static async Task<bool> DeleteAsync(Control owner, RemoteConnection connection, Action<string, InfoSeverity> show)
    {
        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(owner), "Verbindung löschen?",
                $"„{connection.Name}“ wird gelöscht – auf allen Geräten, die mit der ThixCloud abgleichen.", "Löschen", isDestructive: true))
        {
            return false;
        }

        try
        {
            LibraryService.DeleteConnection(connection.Id);
            show($"„{connection.Name}“ wurde gelöscht.", InfoSeverity.Success);
            return true;
        }
        catch (BusinessException exception)
        {
            show(exception.Message, InfoSeverity.Error);
            return false;
        }
    }

    /// <summary>Hide what does not apply: domain and display options only where the protocol has them, the key file only for SSH.</summary>
    // "Verbindung in Matgate": the connections of the chosen Matgate with this protocol (from the copy of its library).
    private void ApplyGateway()
    {
        var viaIndex = _via.SelectedIndex;
        var account = viaIndex > 0 && viaIndex <= _accounts.Count ? _accounts[viaIndex - 1] : null;
        _matgateField.IsVisible = account is not null;
        if (_matgateConnection.SelectedIndex >= 0 && _matgateConnection.SelectedIndex < _matgateItems.Count)
        {
            _matgateKeep = _matgateItems[_matgateConnection.SelectedIndex].Id;
        }

        var protocol = (ConnectionProtocol)Math.Max(0, _protocol.SelectedIndex);
        var library = account is { IsSignedIn: true } ? MatgateService.Library(account.Id) : null;
        _matgateItems = [.. (library?.Connections ?? []).Where(item => item.ProtocolKind == protocol)];
        _matgateConnection.ItemsSource = _matgateItems.Select(item =>
            $"{item.Name} · {item.Host}{(item.Port > 0 ? ":" + item.Port.ToString(CultureInfo.InvariantCulture) : "")}{(item.Folder.Length > 0 ? " (" + item.Folder.Replace("/", " › ") + ")" : "")}").ToList();
        _matgateConnection.SelectedIndex = _matgateKeep is { } keep ? _matgateItems.ToList().FindIndex(item => item.Id == keep) : -1;
        _matgateConnection.PlaceholderText = account is null ? ""
            : !account.IsSignedIn ? "Erst bei diesem MatGate-Server anmelden (MatGate-Server › Anmelden)"
            : library is null ? "Die Verbindungen dieses MatGate-Servers sind noch nicht gelesen"
            : _matgateItems.Count == 0 ? "Keine Verbindung dieses Protokolls auf dem MatGate-Server"
            : "Bitte wählen";
        _sessionOnMatgateRow.IsVisible = account is not null && protocol.IsScreen();
        ApplyWatchOnly();
    }

    // A Matgate connection the user may only watch opens as a session on Matgate only.
    private void ApplyWatchOnly()
    {
        var index = _matgateConnection.SelectedIndex;
        var watchOnly = index >= 0 && index < _matgateItems.Count && _matgateItems[index].IsWatchOnly;
        if (watchOnly)
        {
            _sessionOnMatgate.IsChecked = true;
        }

        _sessionOnMatgate.IsEnabled = !watchOnly;
    }

    private void ApplyProtocol()
    {
        var protocol = (ConnectionProtocol)Math.Max(0, _protocol.SelectedIndex);
        var usesCredential = _credential.SelectedIndex > 0;
        _port.Watermark = $"Standard: {RemoteConnection.DefaultPort(protocol)}";
        var kind = protocol.KindOf();
        _userField.IsVisible = !usesCredential;
        _domainField.IsVisible = protocol.HasDomain() && !usesCredential;
        _keyField.IsVisible = protocol.HasKeyFile();
        _keyTextField.IsVisible = protocol.HasKeyFile();
        var desk = protocol.IsDesk();
        _displayTab.IsVisible = kind == ConnectionKind.Screen && !desk;
        _signInTab.IsVisible = _gatewayTab.IsVisible = !desk;
        _deskIdField.IsVisible = _deskAccountField.IsVisible = _deskModeField.IsVisible = desk;
        _keyboardRow.IsVisible = _certificateRow.IsVisible = _monitorRow.IsVisible = _driveRow.IsVisible = _soundRow.IsVisible = protocol == ConnectionProtocol.Rdp;
        _addressRow.IsVisible = kind != ConnectionKind.Web && !desk;
        _urlField.IsVisible = kind == ConnectionKind.Web;
        _rootField.IsVisible = kind == ConnectionKind.Files;
        _databaseField.IsVisible = kind == ConnectionKind.Database;
        _generalCertificateRow.IsVisible = protocol.HasCertificate() && protocol != ConnectionProtocol.Rdp;
        ApplyGateway();
        if (_layout.Tabs.SelectedItem is TabItem { IsVisible: false })
        {
            _layout.Tabs.SelectedIndex = 0;
        }
    }

    private RemoteConnection Collect()
    {
        var portText = (_port.Text ?? "").Trim();
        int port;
        if (portText.Length == 0)
        {
            port = 0;
        }
        else if (!int.TryParse(portText, NumberStyles.Integer, CultureInfo.InvariantCulture, out port))
        {
            throw new BusinessException("Der Port ist eine Zahl zwischen 1 und 65535 (leer: Standard).", nameof(RemoteConnection.Port));
        }

        var credentialIndex = _credential.SelectedIndex;
        var viaIndex = _via.SelectedIndex;
        var folderIndex = _folder.SelectedIndex;
        var protocol = (ConnectionProtocol)Math.Max(0, _protocol.SelectedIndex);
        var deskIndex = _deskAccount.SelectedIndex;
        return (_existing ?? new RemoteConnection()) with
        {
            Name = _name.Text ?? "",
            Protocol = protocol,
            Host = (protocol.IsDesk() ? _deskId.Text : _host.Text) ?? "",
            // No account chosen: a connection that came from another computer keeps the account it names (the business layer decides).
            DeskAccountId = !protocol.IsDesk() ? null : deskIndex >= 0 && deskIndex < _deskAccounts.Count ? _deskAccounts[deskIndex].Id : _existing?.DeskAccountId,
            DeskViewOnly = protocol.IsDesk() && _deskMode.SelectedIndex == 1,
            Port = port,
            FolderId = folderIndex > 0 && folderIndex <= _folders.Count ? _folders[folderIndex - 1].Id : null,
            IsFavorite = _favorite.IsChecked == true,
            CredentialId = credentialIndex > 0 && credentialIndex <= _credentials.Count ? _credentials[credentialIndex - 1].Id : null,
            UserName = credentialIndex > 0 ? "" : _user.Text ?? "",
            Domain = credentialIndex > 0 ? "" : _domain.Text ?? "",
            KeyFile = _keyFile.Text ?? "",
            Url = _url.Text ?? "",
            RootPath = _rootPath.Text ?? "",
            Database = _database.Text ?? "",
            Quality = (SessionQuality)Math.Max(0, _quality.SelectedIndex),
            Resolution = _resolution.Text ?? "auto",
            KeyboardLayout = KeyboardLayouts[Math.Max(0, _keyboard.SelectedIndex)].Id,
            IgnoreCertificate = _ignoreCertificate.IsChecked == true,
            Monitors = MonitorSetting(),
            PlaySound = _playSound.IsChecked == true,
            Drives = _driveMode.SelectedIndex switch { 1 => "*", 2 => _driveFolders.Text ?? "", _ => "" },
            Via = viaIndex > 0 ? ConnectVia.Matgate : ConnectVia.Direct,
            MatgateAccountId = viaIndex > 0 && viaIndex <= _accounts.Count ? _accounts[viaIndex - 1].Id : null,
            MatgateConnectionId = viaIndex > 0
                ? (_matgateConnection.SelectedIndex >= 0 && _matgateConnection.SelectedIndex < _matgateItems.Count ? _matgateItems[_matgateConnection.SelectedIndex].Id : _matgateKeep)
                : null,
            SessionOnMatgate = viaIndex > 0 && _sessionOnMatgate.IsChecked == true,
            Notes = _notes.Text ?? "",
            Tags = _tags.Text ?? "",
        };
    }

    /// <summary>The monitors of this computer as check boxes ("1: 2560 × 1440, Hauptmonitor"), the chosen ones ticked.</summary>
    private void LoadMonitors(string setting)
    {
        var chosen = SessionDisplay.Chosen(setting);
        var available = SessionDisplay.Ordered(SessionHub.AvailableMonitors());
        _monitorChecks.Clear();
        _monitorChoices.Children.Clear();
        var count = Math.Max(available.Count, chosen.Count == 0 ? 0 : chosen.Max());
        for (var number = 1; number <= count; number++)
        {
            var text = number <= available.Count
                ? $"Monitor {number}: {available[number - 1].Width} × {available[number - 1].Height}{(available[number - 1].Primary ? ", Hauptmonitor" : "")}"
                : $"Monitor {number} (hier nicht angeschlossen)";
            var check = new CheckBox { Content = text, IsChecked = chosen.Contains(number) };
            AutomationProperties.SetName(check, $"Monitor {number}");
            _monitorChecks.Add(check);
            _monitorChoices.Children.Add(check);
        }

        _monitorMode.SelectedIndex = setting switch
        {
            "" => 0,
            "one" => 1,
            "all" => 2,
            _ => 3,
        };
        _monitorChoices.IsVisible = _monitorMode.SelectedIndex == 3;
    }

    private string MonitorSetting() => _monitorMode.SelectedIndex switch
    {
        1 => "one",
        2 => "all",
        3 => string.Join(",", _monitorChecks.Select((check, index) => (check, number: index + 1)).Where(item => item.check.IsChecked == true).Select(item => item.number)),
        _ => "",
    };

    private async Task AddFolderAsync()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage)
        {
            return;
        }

        var folders = await storage.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = "Ordner für die Sitzung", AllowMultiple = true });
        var paths = folders.Select(folder => folder.TryGetLocalPath()).OfType<string>().ToList();
        if (paths.Count > 0)
        {
            var current = (_driveFolders.Text ?? "").TrimEnd();
            _driveFolders.Text = string.Join("\n", new[] { current }.Where(text => text.Length > 0).Concat(paths));
        }
    }

    private RemoteConnection? TrySave()
    {
        RemoteConnection? saved = null;
        if (_layout.Run(() => saved = LibraryService.SaveConnection(Collect(), NewPrivateKey())))
        {
            _existing = saved;
            var keyStored = SshKeys.IsStored(saved!.Id);
            _keyText.Text = "";
            _keyText.Watermark = keyStored ? "Gespeichert – leer lassen, um ihn zu behalten" : _keyText.Watermark;
            _removeKey.IsChecked = false;
            _removeKey.IsVisible = keyStored;
        }

        return saved;
    }

    // The pasted key: null keeps the stored one, "" removes it.
    private string? NewPrivateKey()
    {
        if (_removeKey.IsChecked == true)
        {
            return "";
        }

        var text = _keyText.Text ?? "";
        return text.Trim().Length > 0 ? text : null;
    }

    private async Task BrowseKeyAsync()
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null)
        {
            return;
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Privaten Schlüssel wählen", AllowMultiple = false });
        if (files.Count > 0 && files[0].TryGetLocalPath() is { } path)
        {
            _keyFile.Text = path;
        }
    }

    private void Leave(string? message)
    {
        _existing = null;
        _newFolder = null;
        Closed?.Invoke(message);
    }
}
