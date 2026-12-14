# MTG Display

A LAN scoreboard for tabletop card games. Run it on the PC attached to your TV,
and every player scans a QR code to get a life counter on their own phone.
Up to 20 matches, five on screen at a time.

Supports both **Magic** (20 life) and **Yu-Gi-Oh** (8000 life), switchable
mid-session from the operator window — the whole board, including the
backdrop, follows the mode.

Windows Setup installs the app, creates a Start menu shortcut, and configures local-network access. Administrator approval is needed during setup; everyday use runs normally.

![The board in Magic mode, five matches with QR codes and life totals](docs/board-mtg.png)

---

## Install and run

1. Download `MTG_Display_Setup_1.2.0.exe` from Releases when available.
2. Run Setup and approve the Windows administrator prompt.
3. Leave **Allow phones on this local network to connect** selected. A desktop shortcut is optional.
4. Open **MTG Display** from Start. The app window opens the scoreboard in your browser.

Setup installs in Program Files and adds an app-specific inbound TCP firewall rule,
limited to the local subnet on all network profiles (including game-store networks
Windows labels Public). This also supports a custom `--port`. It does not rely on
Windows showing its automatic firewall popup. Organization policies or existing
blocking rules may still prevent connections; setup reports rule-creation failures.

Keep the app window open while playing. **Open scoreboard** and **Open operator
controls** reopen browser windows; **Stop and exit** stops phone connections after
confirmation. Closing a browser tab does not stop the app.

Rerun Setup to upgrade or repair network access. Uninstall through **Settings >
Apps > Installed apps > MTG Display**. Uninstall removes the installed app,
shortcuts, and installer-created firewall rule. Saved matches in Local AppData
are retained. Existing portable copies and their old firewall rules are untouched.

---

## Using it

**The board** shows five matches at a time, scaling to fill the screen from
1080p up to 4K. Each player gets a QR code linking to their own phone counter.
Low totals turn red, so a table in trouble is visible from across the room.

**The operator window** (the `Operator` button, top right) is the control panel:

| Control | What it does |
| --- | --- |
| Page / Hide This Page | Move between pages, or clear the five matches on screen |
| Show All Matches | Bring every match back |
| Auto Cycle + 15/30/60s | Rotate through pages automatically |
| Magic (20) / Yu-Gi-Oh (8000) | Switch life-point system for all matches |
| Reset Life | Reset the current page back to starting life |
| All Matches | Tick to show, untick to hide — hidden matches vanish and the rest close ranks |
| Reset Everything | Clear all names, titles and life totals |

As matches finish, untick them. Remaining matches consolidate so the board never
shows empty slots.

<img src="docs/operator.png" alt="The operator control window" width="380">

**Switching life systems changes the whole board**, backdrop included, and
resets every total to the new starting life:

![The same board in Yu-Gi-Oh mode, all totals at 8000](docs/board-yugioh.png)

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
--no-browser         do not auto-open the board
```

Pass them on the command line — `MTG_Display.exe --ip 192.168.1.50 --port 8090`.
To keep a setting permanently, make a shortcut to the `.exe` and add the flags to
the end of its Target field; double-clicking the shortcut then always uses them.

The server ranks the PC's network adapters and prefers real LAN addresses, so
VPNs (Tailscale, WireGuard) and virtual adapters (Hyper-V, Docker, VirtualBox)
do not hijack the QR codes. Use `--ip` if it still picks wrong.

---

## Running from source

The `.exe` is just this Python program frozen with PyInstaller. Only the standard
library is used, so any Python 3.11+ runs it as-is:

```bash
python server.py
```

If there is no Python on the machine, fetch a private one — Python's official
embeddable package, unpacked into `python/`, nothing installed:

```
powershell -ExecutionPolicy Bypass -File scripts\setup_python.ps1
```

Then double-click `run_from_source.bat`, which serves straight out of the folder
so edits to the HTML, CSS and JS show up on a restart with no rebuild.

### Building Windows Setup

Use full Python 3.12 with Tkinter (the embeddable runtime is only for the console
server), PyInstaller 6.22.3, and Inno Setup 6. Run:

```powershell
python -m pip install pyinstaller==6.22.3
./scripts/build_windows.ps1
```

`-Python`, `-ISCC`, and `-Version` override the build tools and version.
The windowed app is `dist/MTG_Display.exe`; Setup is under `dist/installer/`.
Publish the Setup executable as the primary release download. The GitHub Actions
**Build Windows installer** workflow also builds a downloadable artifact on manual
runs and version tags; it does not publish a release automatically.

Before release, test install, rerun/upgrade, phone access, and uninstall in a
Windows VM, including a standard user launching the app after administrator setup.
Check both Private and Public network profiles and policy-blocked firewall setup.

---

## Troubleshooting

**Phones cannot connect, board works on the PC**
Same Wi-Fi? Guest networks and cellular data are the usual culprits. Otherwise
rerun Setup with local-network access selected. Guest Wi-Fi client isolation or organization firewall policy may require the network administrator.

**QR codes are blank squares**
They are generated by `api.qrserver.com`, so they need internet. The typed link
under each code still works without it.

**"Port 8080 is already in use"**
Use `--port 8090`. On Windows, Hyper-V and WSL sometimes reserve port ranges —
check with `netsh interface ipv4 show excludedportrange protocol=tcp`.

**SmartScreen warns about the .exe**
It is unsigned. Click "More info" then "Run anyway", or run from source instead.

---

## Repo layout

| path | what it is |
| --- | --- |
| `desktop.py` | native app window and server lifecycle |
| `installer/MTG_Display.iss` | setup, shortcuts, firewall rule and uninstall |
| `scripts/build_windows.ps1` | application and installer build |
| `server.py` | the whole backend — stdlib HTTP server, state file, LAN address ranking |
| `index.html` `script.js` `styles.css` | the board |
| `match.html` `match.js` | the phone counter, served at `/match/<n>/player/<1\|2>` |
| `operator.html` `operator.js` | the operator control window |
| `Pictures/` | the two backdrops, one per life mode |
| `Icons/` | app icons; `MTG_Cards.ico` is the one the build uses |
| `MTG_Display.spec` | PyInstaller recipe |
| `ALLOW_FIREWALL.bat` | legacy helper for old portable releases only |
| `run_from_source.bat` | dev only — runs `server.py` via `python/` |
| `scripts/setup_python.ps1` | dev only — fetches the embeddable Python into `python/` |
| `scripts/gen_icon.py` | one-off, regenerates the icons |

---

## License

Code is MIT licensed — see [LICENSE](LICENSE).

This is an unofficial fan project. It is not affiliated with, endorsed by, or
sponsored by Wizards of the Coast or Konami. *Magic: The Gathering* and
*Yu-Gi-Oh!* are trademarks of their respective owners. The bundled background
images are original artwork.
