<p align="center"><img src="branding/png/thixgate-full.png" alt="ThixGate" width="420"></p>

# ThixGate

**Remote-Verbindungen an einem Ort – für Windows und macOS.** Ordner, Verbindungen (Remote Desktop, VNC, SSH, Dateien über SFTP, FTP,
SMB und WebDAV, Websites, Datenbanken) und gespeicherte Zugangsdaten in einer Bibliothek. Alles öffnet als Tab im Hauptfenster: Remote
Desktop und VNC mit der Engine von [Matgate](https://github.com/Real-TTX/Matgate) (das Bild wird ohne Umweg gezeichnet), SSH im eigenen
Terminal, Dateien und Datenbanken mit Matgates Code, Websites im Browser des Systems.

ThixGate ist die **On-Premise-Alternative** zu Matgate und braucht es nicht. Wer mag, gleicht die Bibliothek über die **ThixCloud**
zwischen seinen Geräten ab (Passwörter nie) und meldet sich bei einem **Matgate** an: dessen Verbindungen erscheinen in ThixGate,
verbunden wird über Matgate.

![Verbindungen](docs/images/main-connections-light.png)

## Funktionen

| | |
|---|---|
| **Bibliothek** | Ordner (auch ineinander), Verbindungen mit Protokoll, Adresse, Port, Benutzer, Notiz, Schlagwörtern und Favoriten. Das **Menü ist die Bibliothek als Baum**: Ordner auf- und zuklappen (ein Klick zeigt ihre Verbindungen), durchsuchen, Doppelklick verbindet, rechte Maustaste für alles Weitere; darunter Zugangsdaten, Matgate und Einstellungen. Dazu die Liste mit Suche, Filter (Protokoll, Ordner, Favoriten), Sortierung und Seiten; in jeder Liste (Verbindungen, Ordner, Zugangsdaten, Matgate) bietet die rechte Maustaste auf einer Zeile ihre Aktionen – Verbinden, Bearbeiten, Duplizieren, Löschen … |
| **Remote Desktop & VNC** | Als **Tab rechts vom Menü** wie in Royal TS (abdocken in ein eigenes Fenster und wieder andocken, oder auf Wunsch immer im eigenen Fenster / Vollbild), mit Matgates Engine (`Mat.Remote`): Bild direkt gezeichnet, Maus, Rad, Tastatur (Scancodes für RDP, Keysyms für VNC), Auflösung folgt dem Fenster, Strg+Alt+Entf, Anmeldung mit NLA. Endet die Sitzung, stehen die Meldung und „Neu verbinden“ wie in Matgate mitten im Bild. Bildqualität wie in Matgate. **Zwischenablage in beide Richtungen** (Text, Bilder und Dateien – kopierte Dateien landen in Explorer / Finder; Strg+V in der Sitzung bringt erst das gerade hier Kopierte hinüber und fügt es dann ein; Text hat Vorrang vor dem Bild, das Excel oder Outlook mitkopieren; bei einer Sitzung auf Matgate Text in beide Richtungen). **Laufwerke:** Ordner oder alle Laufwerke dieses Computers erscheinen im Explorer des Remote-PCs. **Mehrere Monitore:** einer, alle oder ausgewählte – je Verbindung oder als Standard. **Statusleiste wie in Matgate:** Bilder/s, Latenz (grün / gelb / rot) und Datenrate mit der letzten Minute als kleinem Graph, ein Klick zeigt alle Werte und den Graph groß; auf Wunsch die Leistungsanzeige im Bild (klein, mittel, groß mit Graph, in jeder Ecke). **Weg** sichtbar: Direkt, Über Matgate (Durchleitung) oder Auf Matgate; über Matgate steht die Latenz in zwei Teilen da – bis Matgate und von Matgate zum Host („12 + 30 ms“, ab einem Matgate, das die zweite meldet). **Anzeige während der Sitzung:** Größe (an Fenster anpassen, wie am Server, fest), Bildqualität (Flüssig, Mittel, Wenig Daten, Schnellste Reaktion – über Matgate sofort, direkt mit „Jetzt neu verbinden“ für die Farben), **Ton** des Remote-Desktops über die Lautsprecher dieses Computers (ein- und ausschaltbar). **Vollbild** mit einer Verbindungsleiste wie in Microsofts Windows App: bündig am oberen Rand, links ein Menü (Verbindungsinformationen, Anzeige, Ton, Strg+Alt+Entf, Leiste immer zeigen), Name und Weg, rechts Minimieren, Vollbild beenden und Trennen. Sie ist versteckt (ein kleiner Griff oben in der Mitte zeigt, wo) und kommt, wenn der Zeiger kurz am oberen Rand bleibt oder den Griff berührt; sie bleibt, solange der Zeiger auf ihr oder knapp darunter ist (unter macOS auch, während die Menüleiste des Systems über ihr liegt) – oder auf Wunsch immer sichtbar. Import aus .rdp-Dateien mit Monitoren und Laufwerken. |
| **SSH** | Im **eigenen Terminal als Tab** (xterm-256color: Farben, Vollbildprogramme wie vim, htop und mc, Maus, Rückblick mit dem Mausrad, Markieren und Kopieren, Einfügen mit Strg+Umschalt+V / Cmd+V), angemeldet mit Passwort, privatem Schlüssel – als Datei oder direkt eingefügt (OpenSSH, PEM, PuTTY; verschlüsselt mit Passphrase) – oder was der Server fragt. Ein eingefügter Schlüssel bleibt geschützt auf diesem Computer (wie Passwörter) und geht nie in die Cloud oder einen Export. Den Schlüssel eines neuen Servers bestätigst du einmal, ein geänderter Schlüssel warnt. Auf Wunsch weiter im Terminal des Systems (Windows Terminal, Terminal.app, ein eigenes) – das Passwort steht dort nie auf einer Befehlszeile; eine Verbindung mit eingefügtem Schlüssel öffnet dann trotzdem im eigenen Terminal. |
| **Dateien** | **SFTP, FTP, SMB und WebDAV** als Dateimanager im Tab (Matgates Code): Ordner wechseln, Neu (Ordner, Datei), Hochladen (Dateien, ganze Ordner, ein Archiv entpackt; oder aus dem Explorer / Finder hineinziehen), Herunterladen (auch Ordner und als ZIP), Öffnen mit dem Programm des Computers, Umbenennen, Löschen, ZIP erstellen, Entpacken (zip, rar, 7z, tar, gz …), Kopieren / Ausschneiden / Einfügen auch zwischen zwei Datei-Tabs. Ein Startordner hält die Verbindung in ihrem Bereich. |
| **Datenbanken** | **SQL Server, MySQL / MariaDB und PostgreSQL** wie in Matgate, bedient wie das Management Studio: Objekt-Explorer (in der Breite ziehbar; rechte Maustaste auf einer Tabelle: **Oberste 100 Zeilen auswählen** – sofort ausgeführt –, Zeilen bearbeiten, Skript als SELECT / CREATE …; Tabellen, Sichten, Prozeduren, Funktionen; Spalten, Schlüssel, Indizes, Fremdschlüssel), Abfragen mit mehreren Ergebnissen (Strg+Enter / F5, nur die Auswahl), Abbrechen, Plan, Verlauf, Zeilen seitenweise und sortiert, **Zeilen bearbeiten** (mit Vorschau, in einer Transaktion), **Tabellen entwerfen**, CREATE-Skripte, Export als CSV oder JSON. |
| **Websites** | Im **Browser des Systems als Tab** (WebView2 / Edge unter Windows, WebKit unter macOS) mit Zurück, Vor, Neu laden und Adresszeile; Anmeldung wie in Matgate (HTTP Basic mit den Zugangsdaten, Proxmox VE / Backup Server automatisch), selbst ausgestellte Zertifikate auf Wunsch, Anmeldungen bleiben je Verbindung. |
| **Zugangsdaten** | Einmal speichern, in vielen Verbindungen verwenden. Passwörter geschützt auf dem Gerät (Windows DPAPI, macOS Schlüsselbund). |
| **ThixCloud** | Ordner, Verbindungen und Zugangsdaten (ohne Passwörter) auf allen Geräten gleich – Anmeldung im Browser oder mit Passwort. Unter „Was abgeglichen wird“ lassen sich „Ordner und Verbindungen“ und „Zugangsdaten“ einzeln abschalten (sie bleiben dann auf diesem Computer, wieder eingeschaltet gleicht alles nach). Nie abgeglichen: Passwörter, eingefügte SSH-Schlüssel, „zuletzt verwendet“, die Matgate-Anmeldung und die Einstellungen. |
| **Matgate** | Optional: Matgate eintragen und **im Browser anmelden** (Passwort, zweiter Faktor, Single Sign-on wie gewohnt, dann „ThixGate zulassen“). Seine Remote-Desktops, Terminals, Dateien, Websites und Datenbanken, mit denen du dort arbeiten darfst (ohne Passwörter), stehen **direkt im Baum** – mit Matgates Ordnern, ohne sie zu übernehmen: Doppelklick verbindet, rechte Maustaste bearbeitet sie in Matgate; übernehmen in die eigene Bibliothek geht auf Wunsch weiter. Verbunden wird **über Matgate** (auch durch seine Tunnel), mit ThixGates Engine und den Passwörtern von diesem Computer – oder als **Sitzung auf Matgate**, wenn nur Matgate das Passwort kennt oder du nur ansehen darfst: Matgate meldet sich an, das Bild kommt zu ThixGate. Mit den Rechten dazu legst du Verbindungen in Matgate an, änderst und löschst sie (nie mit Passwort). |
| **Import / Export** | `.rdp`-Dateien und die eigene Bibliothek (`*.thixgate.json`, ohne Passwörter). |
| **Desktop** | Infobereich / Menüleiste mit Favoriten und zuletzt verwendeten Verbindungen, Autostart, Hell/Dunkel, Updates über das Netz (auf Wunsch vollautomatisch; ein Update aus dem Fenster startet ThixGate danach mit Fenster wieder, eines im Hintergrund im Infobereich), Setup ohne Administratorrechte (Windows), App-Bundle (macOS). |
| **Desk (Fernwartung)** | Optional: einen **Desk-Server** (Matgate ab 0.66 oder MatDesk – alles, was die Desk-API v1 spricht, erkannt über `/app/api/desk/info`) unter „Desk“ eintragen und im Browser anmelden. Eine Verbindung vom Typ **Desk** ist eine **Desk-ID @ Konto**: ein PC, der seinen Bildschirm freigibt (QuickDesk, ThixDesk „Diesen PC freigeben“, ein Agent im Desk-Modus). Sie öffnet im selben Betrachter wie ein Remote-Desktop (Bild, Maus, Tastatur, Strg+Alt+Entf, Vollbild, Statusleiste), mit dem Ablauf der Desk-API wie in ThixDesk: Kennwort des anderen PCs (er prüft es, drei Versuche), dann fragt die Person dort „Zulassen?“ – „Warte auf Bestätigung am anderen PC …“, bei Nein „Abgelehnt“. Das Bild kommt als *tiles* (verlustfrei). **Steuern oder nur ansehen** (Desk-API Schritt 10, Matgate ab 0.71, Funktion `viewmode`): die Verbindung hat einen Modus – „Steuern“ (Standard) oder „Nur ansehen“; der andere PC nennt ihn in seiner Nachfrage, und beim Nur-Ansehen kommt nichts von ThixGate beim PC an (der PC und der Server halten es zusätzlich durch). In der Sitzung zeigt eine Plakette den Modus („Nur ansehen“ gelb, „Steuern“ grün), daneben steht die Richtung („Sie sehen / Sie steuern <Name>“, auch im Tab und im Fenstertitel); „Steuerung anfordern“ fragt die Person am anderen PC, ihre Antwort (zugelassen, abgelehnt, keine Antwort, zurückgenommen) steht in Worten am unteren Bildrand. Kann der andere PC nur Steuern (älteres Programm), sagt ThixGate es und bietet „Stattdessen steuern“ an. Die Desk-ID eines PCs ist bei Servern mit `pcid` fest (der Server vergibt sie pro PC und behält sie 90 Tage ohne Nutzung): eine gespeicherte Verbindung „Desk-ID @ Konto“ bleibt also gültig, solange der PC genutzt wird – ThixGate selbst gibt keinen Bildschirm frei und braucht keinen PC-Schlüssel. ![Nur ansehen](docs/images/session-desk-view.png) Zwischenablage, Ton und H.264 kommen später (Matgate `docs/thixdesk-plan.md`, Schritt 9). |
| **Richtlinien** | `LockConfiguration`, `DisableCloud`, `DisableUpdates`, `DisableMatgate`, `DisableSavedPasswords` – Windows `HKLM\SOFTWARE\Policies\ThixGate`, macOS Profil `info.schmoldt.thixgate`. |

| | |
|---|---|
| ![Verbindung](docs/images/main-connection-form-general-light.png) | ![Sitzung im Tab](docs/images/session-tab.png) |
| ![Remote Desktop mit Statusleiste und Leistungsanzeige](docs/images/session-status.png) | ![Vollbild mit der Verbindungsleiste am oberen Rand](docs/images/session-fullscreen.png) |
| ![SSH im Tab](docs/images/session-ssh.png) | ![Dateien im Tab](docs/images/session-files.png) |
| ![Datenbank im Tab](docs/images/session-database.png) | ![Zugangsdaten](docs/images/main-credentials-dark.png) |
| ![Einstellungen](docs/images/main-settings-cloud-light.png) | |
| ![Matgate-Verbindungen](docs/images/main-matgate-connections-light.png) | ![Verbindung in Matgate](docs/images/main-matgate-connection-form-dark.png) |
| ![Desk-Server](docs/images/main-desk-light.png) | ![Desk-Server bearbeiten](docs/images/main-desk-form-dark.png) |

## Installation

- **Windows:** `ThixGateSetup.exe` aus den [Releases](https://github.com/Real-TTX/ThixGate/releases) – installiert für dein Konto, ohne Administratorrechte.
- **macOS:** `ThixGate-macOS-arm64.dmg` (Apple Silicon) bzw. `-x64.dmg` (Intel) öffnen und ThixGate in „Programme“ ziehen.

Kanäle: `main` → Release (`0.1.<build>-<datum>`), `dev` → Nightly (`nightly-<build>-<datum>`); installierte Versionen aktualisieren sich selbst.

## Entwicklung

```
git clone --recurse-submodules https://github.com/Real-TTX/ThixGate.git
dotnet build ThixGate.slnx
dotnet test ThixGate.slnx
```

Aufbau, Regeln und Tests: [CLAUDE.md](CLAUDE.md). Logo: [branding/](branding/README.md).

© Matthias Schmoldt
