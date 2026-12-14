# MTG Display

A LAN scoreboard for tabletop card games. Run it on the PC attached to your TV,
and every player scans a QR code to get a life counter on their own phone.
Up to 20 matches, five on screen at a time.

Supports both **Magic** (20 life) and **Yu-Gi-Oh** (8000 life), switchable
mid-session — the whole scoreboard, including the backdrop, follows the game.

It is a Windows app: one window to run the event from, one window for the TV.
Phones need nothing installed; they open a web page the app serves on your
local network.

![The scoreboard in Magic mode, five matches with QR codes and life totals](docs/board-mtg.png)

---

## Install and run

1. Download `MTG_Display_Setup_2.0.0.exe` from Releases when available.
2. Run Setup and approve the Windows administrator prompt.
3. Leave **Allow phones on this local network to connect** selected. A desktop shortcut is optional.
4. Open **MTG Display** from Start. The operator window and the scoreboard open.

Nothing else needs installing: the .NET runtime the app uses is inside
`MTG_Display.exe`.

Setup installs in Program Files and adds an app-specific inbound TCP firewall rule,
limited to the local subnet on all network profiles (including game-store networks
Windows labels Public). This also supports a custom `--port`. It does not rely on
Windows showing its automatic firewall popup. Organization policies or existing
blocking rules may still prevent connections; setup reports rule-creation failures.

Keep the operator window open while playing; closing it (after a confirmation)
stops the phone counters. Closing the scoreboard window does not stop anything.

Rerun Setup to upgrade or repair network access. Uninstall through **Settings >
Apps > Installed apps > MTG Display**. Uninstall removes the installed app,
shortcuts, and installer-created firewall rule. Saved matches in Local AppData
are retained.

**Upgrading from 1.x** (the Python version): run the 2.0.0 Setup over it. Your
matches carry over (same save file), phones use the same addresses, and an OBS
overlay reading `/api/state` keeps working.

---

## Using it

### The operator window

<img src="docs/operator.png" alt="The operator window: match list, the picked match, scoreboard controls" width="820">

| Where | What it does |
| --- | --- |
| Top bar | Shows the address phones use, and switches between **Magic · 20** and **Yu-Gi-Oh · 8000** (sets every match to the new starting life, after a confirmation) |
| **Matches** (left) | All 20 matches with names and life. Click one to work on it. **Hide** / **Show** takes a match off or back on the scoreboard; the rest close ranks so there are no empty slots. **Show all** brings every match back |
| The picked match (right) | Match title, both names, and life: the big −/+ buttons (hold to repeat) or click the number and type an exact total. **Reset life** resets this match. Each player's QR code and link are here too |
| **Scoreboard** (bottom right) | Open or close the scoreboard window, full screen, previous / next page, change page by itself every 15, 30 or 60 seconds, **Reset life on this page**, **Hide this page** (for a finished round) |
| **Reset everything…** | Clears every title, name and life total and shows all matches |

Buttons are sized for a touch screen as well as a mouse. Changes made on phones
show up here within a moment, and the other way round.

### The scoreboard window

Shows five matches at a time, scaled as one piece to whatever the window or TV
is, from 720p to 4K. Each player gets a QR code linking to their own phone
counter. Low totals turn red, so a table in trouble is visible from across the
room.

Drag the scoreboard to the TV or projector, then press **Full screen** in the
operator window (or F11, or double-click the scoreboard). Esc leaves full
screen; the arrow keys turn pages.

**Switching games changes the whole scoreboard**, backdrop included, and resets
every total to the new starting life:

![The same scoreboard in Yu-Gi-Oh mode](docs/board-yugioh.png)

### Phones

A player scans their QR code, or types the address shown under **Phone
counter**, and gets their life total with −5 / −1 / +1 / +5, their name, and a
reset for their match. Phones must be on the same Wi-Fi as the PC.

The scoreboard is also still available as a web page at the phone address
(`http://<pc-address>:8080/`), for a second screen driven by another computer.

**Match state is saved automatically** to
`%LOCALAPPDATA%\MTG_Display\state.json`. Delete that file to wipe everything.

---

## Showing a match in OBS

`GET /api/state` can be read by a page from another origin (it sends
`Access-Control-Allow-Origin: *`), so an OBS browser source that shows an overlay
from a local file can follow one match: names, life totals, life mode and title.
Load the overlay by address (`file:///C:/.../overlay.html`) rather than with OBS's
**Local file** tick, which blocks requests to this PC. The routes that change a
match are not opened up this way.

---

## Options

```
--ip 192.168.1.50    force the address used in QR codes
--port 8090          use a different port
--no-scoreboard      do not open the scoreboard window at start
--data-dir C:\path   keep state.json somewhere else
--this-pc-only       listen on this PC only (no phones); for trying things out
```

Pass them on the command line — `MTG_Display.exe --ip 192.168.1.50 --port 8090`.
To keep a setting permanently, make a shortcut to the `.exe` and add the flags to
the end of its Target field; double-clicking the shortcut then always uses them.

The app ranks the PC's network adapters and prefers real LAN addresses, so
VPNs (Tailscale, WireGuard) and virtual adapters (Hyper-V, Docker, VirtualBox)
do not hijack the QR codes. Use `--ip` if it still picks wrong.

---

## Building from source

Needs the [.NET 8 SDK](https://dotnet.microsoft.com/download) (or newer) on Windows.

```powershell
dotnet test MTG_Display.sln                 # build everything and run the tests
dotnet run --project src/MtgDisplay.App     # run the app
```

To try it without touching your saved matches or the network:

```powershell
dotnet run --project src/MtgDisplay.App -- --this-pc-only --port 8090 --data-dir C:\temp\mtg-try
```

### Building Windows Setup

Needs Inno Setup 6 as well.

```powershell
./scripts/build_windows.ps1
```

It runs the tests, publishes one self-contained `dist/app/MTG_Display.exe`, and
builds Setup under `dist/installer/`. `-SkipInstaller` stops after the exe;
`-ISCC` points at Inno Setup if it is not in the default place. The version
comes from `Directory.Build.props` (keep `installer/MTG_Display.iss` in step).
Publish the Setup executable as the primary release download. The GitHub Actions
**Build Windows installer** workflow builds a downloadable artifact on manual
runs and version tags; it does not publish a release automatically.

Before release, test install, upgrade over the previous version, phone access,
and uninstall in a Windows VM, including a standard user launching the app after
administrator setup. Check both Private and Public network profiles and
policy-blocked firewall setup.

---

## Troubleshooting

**Phones cannot connect, the app works on the PC**
Same Wi-Fi? Guest networks and cellular data are the usual culprits. Otherwise
rerun Setup with local-network access selected. Guest Wi-Fi client isolation or
organization firewall policy may require the network administrator.

**"Port 8080 is already in use"**
MTG Display is probably already running; look for it on the taskbar. To run on
another port use `--port 8090`. Hyper-V and WSL sometimes reserve port ranges —
check with `netsh interface ipv4 show excludedportrange protocol=tcp`.

**QR codes point at the wrong address**
Start with `--ip` and the PC's address on the Wi-Fi the phones use.

**QR codes are blank on the web-page scoreboard**
Only that page draws them through `api.qrserver.com`, so it needs internet. The
app's own scoreboard window draws its codes itself and works offline.

**SmartScreen warns about Setup**
It is unsigned. Click "More info" then "Run anyway", or build from source instead.

---

## Repo layout

| path | what it is |
| --- | --- |
| `src/MtgDisplay.Core` | match state, save file, LAN address ranking and the small web server for phones and OBS (no UI) |
| `src/MtgDisplay.App` | the Windows app (WPF): operator window, scoreboard window, QR codes |
| `tests/MtgDisplay.Tests` | tests for the state rules, the save file and every web route |
| `tests/MtgDisplay.App.Tests` | tests that press the operator window's buttons and check the matches and the scoreboard |
| `web/` | pages served to phones and browsers: `match.*` is the phone counter (`/match/<n>/player/<1\|2>`), `index.html` + `script.js` the web-page scoreboard, `Pictures/` the two backdrops. Carried inside the exe |
| `installer/MTG_Display.iss` | setup, shortcuts, firewall rule and uninstall |
| `scripts/build_windows.ps1` | tests, application and installer build |
| `Icons/` | app icons; `MTG_Cards.ico` is the one the build uses |
| `Directory.Build.props` | version and compiler settings for all projects |
| `ALLOW_FIREWALL.bat` | legacy helper for old portable releases only |
| `scripts/gen_icon.py` | one-off, regenerates the icons (needs Python) |

The JSON that phones and OBS read (`lifeMode`, `matches[title, hidden,
players[name, life]]`) and the `/api/...` routes are unchanged from 1.x; keep
them that way.

---

## License

Code is MIT licensed — see [LICENSE](LICENSE). Third-party software carried in
the app is listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

This is an unofficial fan project. It is not affiliated with, endorsed by, or
sponsored by Wizards of the Coast or Konami. *Magic: The Gathering* and
*Yu-Gi-Oh!* are trademarks of their respective owners. The bundled background
images are original artwork.
