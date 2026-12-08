using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using MatDesktop;
using ThixGate.Controls;
using ThixGate.Core.Business;
using ThixGate.Core.Models;
using ThixGate.Dialogs;

namespace ThixGate.Pages;

/// <summary>
/// "Desk": the desk servers this computer knows (Matgate, MatDesk, MatRemote - everything that speaks the Desk-API v1; optional). A connection
/// of the type "Desk" is a Desk-ID on one of them ("Desk-ID @ Konto"). Each row: name, address, what the server is, who is signed in and how many
/// connections use it. Below: Desk-Server hinzufügen, Bearbeiten, Anmelden, Prüfen, Im Browser öffnen … Entfernen.
/// </summary>
public sealed class DeskPage : UserControl
{
    private readonly ListLayout<DeskAccount> _layout;
    private readonly Button _new = Ui.Button("plus", "Desk-Server hinzufügen", "MatButton.Primary");
    private readonly Button _edit = Ui.Button("edit", "Bearbeiten");
    private readonly Button _signIn = Ui.Button("login", "Anmelden");
    private readonly Button _check = Ui.Button("plug", "Prüfen");
    private readonly Button _open = Ui.Button("external", "Im Browser öffnen");
    private readonly Button _delete = Ui.Button("trash", "Entfernen", "MatButton.Danger");

    public DeskPage()
    {
        _layout = new ListLayout<DeskAccount>("Desk",
            "Ein Desk-Server (Matgate, MatDesk oder MatRemote) vermittelt Fernwartung: ein PC meldet sich dort mit einer Desk-ID, du siehst ihn in ThixGate wie einen Remote-Desktop. Der andere PC wird immer gefragt, bevor du etwas siehst. Eine Verbindung vom Typ „Desk“ nennt die Desk-ID und das Konto hier.",
            "Name oder Adresse suchen", "Desk-Server", Row);
        _layout.Toolbar.Changed += (_, _) => Refresh();
        _layout.Actions.Children.AddRange([_new, _edit, _signIn, _check, _open, _delete]);
        ActionBar.SetSeparated(_delete, true);
        _layout.SelectionChanged += (_, _) => ApplyButtons();
        _layout.ItemActivated += (_, account) => Ui.MainOf(this)?.ShowDeskForm(account.Id);
        _new.Click += (_, _) => Ui.MainOf(this)?.ShowDeskForm(null);
        _edit.Click += (_, _) =>
        {
            if (_layout.SelectedItem is { } account)
            {
                Ui.MainOf(this)?.ShowDeskForm(account.Id);
            }
        };
        _signIn.Click += async (_, _) =>
        {
            if (_layout.SelectedItem is { } account)
            {
                await DeskForm.SignInOrOutAsync(this, account, _layout.Message.Show);
            }
        };
        _check.Click += async (_, _) =>
        {
            if (_layout.SelectedItem is { } account)
            {
                await CheckAsync(account, _layout.Message.Show);
            }
        };
        _open.Click += (_, _) =>
        {
            if (_layout.SelectedItem is { } account)
            {
                Ui.OpenExternal(DeskServers.BrowserAddress(account.Id));
            }
        };
        _delete.Click += async (_, _) =>
        {
            if (_layout.SelectedItem is { } account)
            {
                await DeskForm.DeleteAsync(this, account, _layout.Message.Show);
            }
        };
        Content = _layout;
        Ui.WhileShown(this, () => SettingsService.Changed += OnChanged, () => SettingsService.Changed -= OnChanged, Refresh);
    }

    public ListBox List => _layout.List;

    public void ShowMessage(string text, InfoSeverity severity) => _layout.Message.Show(text, severity);

    public static async Task CheckAsync(DeskAccount account, Action<string, InfoSeverity> show)
    {
        show($"Prüfe „{account.Name}“ …", InfoSeverity.Info);
        try
        {
            var result = await DeskServers.RecheckAsync(account.Id);
            show(result.Message, result.IsDeskServer ? InfoSeverity.Success : InfoSeverity.Warning);
        }
        catch (BusinessException exception)
        {
            show(exception.Message, InfoSeverity.Error);
        }
    }

    public void Refresh()
    {
        var locked = AccessPolicy.IsConfigurationLocked;
        _layout.ShowPolicy(AccessPolicy.IsMatgateDisabled
            ? "Von deiner Organisation festgelegt: Matgate und Desk sind ausgeschaltet (Richtlinie DisableMatgate)."
            : locked ? ListLayout<DeskAccount>.LockedNote("Desk-Server") : null);
        var search = _layout.Toolbar.SearchText;
        var all = DeskServers.Accounts();
        var list = all.Where(account => search.Length == 0
                || account.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                || account.ServerUrl.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(account => account.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var empty = all.Count == 0
            ? new EmptyState("share", "Kein Desk-Server eingerichtet", "ThixGate braucht keinen. Hast du ein Matgate, MatDesk oder MatRemote für Fernwartung, trägst du es hier ein.", locked || AccessPolicy.IsMatgateDisabled ? null : NewButton())
            : new EmptyState("search", "Nichts gefunden", "Kein Desk-Server passt zur Suche.");
        _layout.Show(list, account => account.Id, all.Count == 1 ? "1 Desk-Server" : $"{all.Count} Desk-Server", empty);
        ApplyButtons();
    }

    private Button NewButton()
    {
        var button = Ui.Button("plus", "Desk-Server hinzufügen", "MatButton.Primary");
        button.Click += (_, _) => Ui.MainOf(this)?.ShowDeskForm(null);
        return button;
    }

    private void OnChanged(object? sender, AppSettings settings) => Ui.Post(Refresh);

    private void ApplyButtons()
    {
        var account = _layout.SelectedItem;
        var allowed = !AccessPolicy.IsConfigurationLocked && !AccessPolicy.IsMatgateDisabled;
        _new.IsEnabled = allowed;
        _edit.IsEnabled = account is not null;
        _check.IsEnabled = _open.IsEnabled = _signIn.IsEnabled = account is not null && !AccessPolicy.IsMatgateDisabled;
        _signIn.Content = new IconLabel { Icon = account?.IsSignedIn == true ? "logout" : "login", Text = account?.IsSignedIn == true ? "Abmelden" : "Anmelden" };
        _delete.IsEnabled = account is not null && !AccessPolicy.IsConfigurationLocked;
    }

    private static Control Row(DeskAccount account)
    {
        var uses = LibraryService.Connections().Count(connection => connection.Protocol.IsDesk() && DeskServers.Resolve(connection.DeskAccountId, connection.DeskServerUrl)?.Id == account.Id);
        var details = new List<string> { account.ServerUrl };
        if (account.IsSignedIn)
        {
            details.Add(account.DisplayName.Length > 0 && account.DisplayName != account.UserName ? $"{account.DisplayName} ({account.UserName})" : account.UserName);
        }

        details.Add(uses == 1 ? "1 Verbindung" : $"{uses} Verbindungen");
        var text = new StackPanel
        {
            Margin = new Thickness(16, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = account.Name, FontWeight = FontWeight.SemiBold, FontSize = MatTokens.Type.FsLg, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = string.Join(" · ", details), TextTrimming = TextTrimming.CharacterEllipsis }.Themed("MatText.Muted"),
            },
        };
        var kind = $"{DeskServers.DisplayKind(account.Kind)}{(account.Version.Length > 0 ? " " + account.Version : "")}";
        var state = account.IsSignedIn
            ? new StatePill("Angemeldet", "check", Tone.Success)
            : new StatePill(account.LastChecked is not null ? kind : "Nicht angemeldet", account.LastChecked is not null ? "plug" : "help-circle", Tone.Muted);
        ToolTip.SetTip(state, account.IsSignedIn ? kind : account.LastChecked is { } at ? $"Zuletzt geprüft {Formats.When(at)}" : null);
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinHeight = 52 };
        row.Children.Add(Ui.IconTile("share", 44, 22));
        row.Children.Add(Ui.Cell(text, 0, 1));
        row.Children.Add(Ui.Cell(state, 0, 2));
        return row;
    }
}

/// <summary>
/// Add / edit a desk server: name, address (checked against <c>/app/api/desk/info</c> when it is saved), and the sign-in in the browser.
/// Buttons: Speichern, Anmelden/Abmelden, Prüfen, Zurück … Entfernen.
/// </summary>
public sealed class DeskForm : UserControl
{
    private readonly EditLayout _layout = new();
    private readonly TextBox _name = new() { Watermark = "Support Büro" };
    private readonly TextBox _url = new() { Watermark = "https://desk.example.com" };
    private readonly TextBlock _signInState = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Button _signIn = Ui.Button("login", "Anmelden");
    private readonly Button _check = Ui.Button("plug", "Prüfen");
    private DeskAccount? _existing;

    public DeskForm()
    {
        AutomationProperties.SetName(_name, "Name");
        AutomationProperties.SetName(_url, "Adresse");
        var general = _layout.AddTab("Allgemein");
        EditLayout.ColumnOf(general).Children.AddRange(
        [
            _layout.Fields.Add(nameof(DeskAccount.Name), "Name", _name, "Leer: der Name, den der Server selbst nennt.", general),
            _layout.Fields.Add(nameof(DeskAccount.ServerUrl), "Adresse", _url, "Die Adresse des Servers (Matgate ab 0.66, MatDesk, MatRemote); ThixGate prüft beim Speichern, ob er Desk spricht.", general),
            FormFields.Row("Anmeldung", "Anmelden öffnet den Server im Browser: dort meldest du dich wie gewohnt an und lässt diesen Computer für die Fernwartung zu (der Server nennt die App „ThixDesk“, weil die Desk-API nur diese Anmeldung kennt). Abmelden geht auch auf dem Server in den Einstellungen unter Geräte.", _signInState, isLast: true),
        ]);

        _layout.Extra.Children.AddRange([_signIn, _check]);
        _signIn.Click += async (_, _) =>
        {
            if (await PersistAsync() is { } account)
            {
                await SignInOrOutAsync(this, account, _layout.Message.Show);
                Load(account.Id);
            }
        };
        _check.Click += async (_, _) =>
        {
            try
            {
                var result = await DeskServers.CheckAsync(_url.Text ?? "");
                _layout.Message.Show(result.Message, result.IsDeskServer ? InfoSeverity.Success : InfoSeverity.Warning);
            }
            catch (BusinessException exception)
            {
                _layout.Fields.ShowError(nameof(DeskAccount.ServerUrl), exception.Message);
            }
        };
        _layout.Save.Click += async (_, _) =>
        {
            if (await PersistAsync() is { } saved)
            {
                Closed?.Invoke($"„{saved.Name}“ wurde gespeichert.");
            }
        };
        _layout.Back.Click += (_, _) => Closed?.Invoke(null);
        _layout.Delete.Content = new IconLabel { Icon = "trash", Text = "Entfernen" };
        _layout.Delete.Click += async (_, _) =>
        {
            if (_existing is { } account && await DeleteAsync(this, account, _layout.Message.Show))
            {
                Closed?.Invoke($"„{account.Name}“ wurde entfernt.");
            }
        };
        Content = _layout;
    }

    public Action<string?>? Closed { get; set; }

    public EditLayout Layout => _layout;

    public TextBox NameBox => _name;

    public TextBox UrlBox => _url;

    public void Load(Guid? accountId)
    {
        _layout.Reset();
        _existing = accountId is { } id ? DeskServers.Find(id) : null;
        _name.Text = _existing?.Name ?? "";
        _url.Text = _existing?.ServerUrl ?? "";
        _layout.SetHead("share", _existing?.Name ?? "Desk-Server hinzufügen",
            _existing is null ? "Matgate, MatDesk oder MatRemote für Fernwartung" : $"{DeskServers.DisplayKind(_existing.Kind)} · {_existing.ServerUrl}");
        _layout.Delete.IsVisible = _existing is not null;
        var allowed = !AccessPolicy.IsConfigurationLocked && !AccessPolicy.IsMatgateDisabled;
        _layout.Save.IsEnabled = _check.IsEnabled = allowed;
        _signIn.IsEnabled = !AccessPolicy.IsMatgateDisabled && (allowed || _existing is not null);
        _layout.Delete.IsEnabled = !AccessPolicy.IsConfigurationLocked;
        var signedIn = _existing?.IsSignedIn == true;
        _signIn.Content = new IconLabel { Icon = signedIn ? "logout" : "login", Text = signedIn ? "Abmelden" : "Anmelden" };
        _signInState.Text = signedIn
            ? $"Angemeldet als {(_existing!.DisplayName.Length > 0 ? _existing.DisplayName : _existing.UserName)} ({_existing.UserName}) – dieser Computer heißt dort „{Core.Infrastructure.AppInfo.MachineName}“."
            : "Nicht angemeldet.";
    }

    /// <summary>Signs in (browser) or out, with the messages on <paramref name="show"/>.</summary>
    public static async Task SignInOrOutAsync(Control owner, DeskAccount account, Action<string, InfoSeverity> show)
    {
        try
        {
            if (account.IsSignedIn)
            {
                if (!await ConfirmDialog.AskAsync(Ui.WindowOf(owner), "Abmelden?",
                        $"Dieser Computer wird bei „{account.Name}“ abgemeldet. Desk-Verbindungen über diesen Server verbinden erst nach einer neuen Anmeldung wieder.",
                        "Abmelden"))
                {
                    return;
                }

                await DeskServers.SignOutAsync(account.Id);
                show($"Bei „{account.Name}“ abgemeldet.", InfoSeverity.Success);
                return;
            }

            show($"Bitte im Browser bei „{account.Name}“ anmelden und den Zugriff für die Fernwartung zulassen (der Server nennt ihn „ThixDesk“) …", InfoSeverity.Info);
            var signedIn = await DeskServers.SignInAsync(account.Id, Ui.OpenExternal);
            show($"Bei „{account.Name}“ angemeldet als {signedIn.UserName}.", InfoSeverity.Success);
        }
        catch (BusinessException exception)
        {
            show(exception.Message, InfoSeverity.Error);
        }
    }

    public static async Task<bool> DeleteAsync(Control owner, DeskAccount account, Action<string, InfoSeverity> show)
    {
        var uses = LibraryService.Connections().Count(connection => connection.Protocol.IsDesk() && DeskServers.Resolve(connection.DeskAccountId, connection.DeskServerUrl)?.Id == account.Id);
        var message = uses == 0
            ? $"„{account.Name}“ wird von diesem Computer entfernt."
            : $"„{account.Name}“ wird entfernt. {uses} Desk-Verbindung(en) bleiben in der Bibliothek, verbinden aber erst wieder, wenn ein Konto für sie gewählt ist.";
        message += account.IsSignedIn ? " Dieser Computer meldet sich dort ab." : " Auf dem Server selbst ändert sich nichts.";
        if (!await ConfirmDialog.AskAsync(Ui.WindowOf(owner), "Desk-Server entfernen?", message, "Entfernen", isDestructive: true))
        {
            return false;
        }

        try
        {
            if (account.IsSignedIn)
            {
                await DeskServers.SignOutAsync(account.Id);
            }

            DeskServers.Delete(account.Id);
            show($"„{account.Name}“ wurde entfernt.", InfoSeverity.Success);
            return true;
        }
        catch (BusinessException exception)
        {
            show(exception.Message, InfoSeverity.Error);
            return false;
        }
    }

    // Saves the form (a new account needs to exist before it can sign in); null when a field is wrong.
    private async Task<DeskAccount?> PersistAsync()
    {
        if (_existing is not null && AccessPolicy.IsConfigurationLocked)
        {
            return _existing;
        }

        DeskAccount? saved = null;
        return await _layout.RunAsync(async () => saved = await DeskServers.SaveAsync((_existing ?? new DeskAccount()) with { Name = _name.Text ?? "", ServerUrl = _url.Text ?? "" }))
            ? _existing = saved : null;
    }
}
