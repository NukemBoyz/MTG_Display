# TCG GameNight

*Called MTG Display until 2.3. The repository, the program file (`MTG_Display.exe`) and the save folder
keep that name, so upgrades, phone addresses and OBS overlays carry on as before.*

A LAN scoreboard for tabletop card games. Run it on the PC attached to your TV,
and every player scans a QR code to get a life counter on their own phone.
Up to 20 matches, five on screen at a time.

Five games, switchable mid-session — the whole scoreboard, backdrop included,
follows the game:

- **Magic** (20 life, two players a table)
- **Magic: Commander** (40 life, two to four players a table, commander damage)
- **Magic: Two-Headed Giant** (two teams of two, each sharing 30 life)
- **Magic: Kings**, also known as Emperor (three against three: a king behind two lords)
- **Yu-Gi-Oh** (8000 Life Points)

It also runs a **tournament** for Magic or Yu-Gi-Oh (Swiss rounds, then a
top-cut bracket, or a straight knockout) and can put a **rules sheet** for any
of the games on the big screen.

It is a Windows app: one window to run the event from, one window for the TV.
Phones need nothing installed; they open a web page the app serves on your
local network.

![The scoreboard in Magic mode, five matches with QR codes and life totals](docs/board-mtg.png)

---

## Install and run

1. Download `TCG_GameNight_Setup_2.3.0.exe` from [Releases](https://github.com/NukemBoyz/MTG_Display/releases/latest).
2. Run Setup and approve the Windows administrator prompt.
3. Leave **Allow phones on this local network to connect** selected. A desktop shortcut is optional.
4. Open **TCG GameNight** from Start. The operator window and the scoreboard open.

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
Apps > Installed apps > TCG GameNight**. Uninstall removes the installed app,
shortcuts, and installer-created firewall rule. Saved matches in Local AppData
are retained.

**Upgrading from MTG Display** (1.x, the Python version, or 2.x): run the new
Setup over it. It stays in the same folder, replaces the old Start menu and
desktop shortcuts and the old firewall rule, and your matches carry over (same
save file). Phones use the same addresses, and an OBS overlay reading
`/api/state` keeps working.

---

## Using it

### The operator window

<img src="docs/operator.png" alt="The operator window: match list, the picked match, scoreboard controls" width="820">

| Where | What it does |
| --- | --- |
| Top bar | The app's version and the address phones use |
| **Life counters · Tournament · Rules** | The three things you can work on. They only change what *you* see; what the room sees is chosen in the Scoreboard bar at the bottom |
| **Game** (top right) | **Magic · 20**, **Commander · 40**, **2-Headed Giant · 30**, **Kings · 20** or **Yu-Gi-Oh · 8000**. Switching sets every match to the new starting life, after a confirmation |
| **Matches** (left) | All 20 matches with names and life. Click one to work on it. **Hide** / **Show** takes a match off or back on the scoreboard; the rest close ranks so there are no empty slots. **Show all** brings every match back |
| The picked match (right) | Match title, names, and life: the big −/+ buttons (hold to repeat) or click the number and type an exact total. **Reset life** resets this match. Each player's QR code and link are here too |
| **Scoreboard** (bottom) | Open or close the scoreboard window, full screen, **Showing: Life counters / Tournament / Rules**, previous / next page, **Cycle** (see below), **Reset life on this page**, **Hide this page** (for a finished round) and **Hide QR codes**. While a rules sheet is on the screen a **Back to life counters** (or **Back to the tournament**) button takes the place of the page arrows, whichever tab you are on |
| **Reset everything…** | Clears every title, name and life total, shows all matches and ends a tournament |

Buttons are sized for a touch screen as well as a mouse. Changes made on phones
show up here within a moment, and the other way round.

**Cycle** changes what the scoreboard shows by itself every 15, 30 or 60
seconds: each page of life counters, then the tournament (while one is
running), then the rules sheet picked on the Rules tab, and round again. The
three **Through** buttons (**Pages**, **Tournament**, **Rules**) are each on or
off; click one to leave it out. Leaving out what is on the screen right now
moves on at once.

**Hide QR codes** takes the phone codes off the scoreboard, in the app's window
and on the web page, and gives the room to the life totals. Phones that have
already scanned keep working.

### Commander

Pick **Commander · 40** as the game. Each table then seats two, three or four
players (the **Players** buttons above the table), everyone starts at 40, and
three tables fit on a scoreboard page. **Same at every table** gives every
table as many players as the one you are looking at: pick **2** and press it
for one-against-one Commander.

<img src="docs/operator-commander.png" alt="A Commander table in the operator window: four players with life and commander damage" width="820">

Commander damage is counted per opponent: on a player's card (or their phone),
the **+** beside an opponent's name adds one damage from that commander and
takes one life as well. At 21 from one commander, or at 0 life, the player is
shown as **OUT** on the scoreboard. **−** takes a mistake back.

![A Commander scoreboard page: three tables of up to four players](docs/board-commander.png)

### Two-Headed Giant

Pick **2-Headed Giant · 30**. Each table seats two teams of two. A team has
**one** life total, starting at 30: whichever head presses a button, on a phone
or in the operator window, the team's total changes. The scoreboard shows the
first team's two heads on top with their life, and the other team below; three
tables fit on a page. At 0 the other team is shown as the winner.

![Two-Headed Giant on the scoreboard: two heads a side sharing one life total](docs/board-giant.png)

### Kings

Pick **Kings · 20** for the three-against-three game also known as Emperor.
Each table seats two teams of a **king** and two **lords**; everyone has their
own life total and starts at 20. Players 1 to 3 are the first team (player 1 is
its king), players 4 to 6 the second (player 4 is its king).

![Kings on the scoreboard: each king behind his two lords, the front line between the teams](docs/board-kings.png)

The scoreboard draws the table the way it is played: the first king on top
with his two lords below him, the front line, then the other team's lords with
their king at the bottom. Two tables fit on a page. The lords are the front
line: they can attack either enemy lord, and a king cannot be attacked while
one of his lords is still in the game. The app keeps track of that for you:

- a king shows **Shielded by the lords** until both of his lords are at 0;
- then he shows **Open to attack** in red;
- a player at 0 is greyed out as **Out**, and when a king falls his whole team
  is shown as **Defeated** and the other king as the winner.

<img src="docs/operator-kings.png" alt="A Kings table in the operator window: each king between his two lords" width="820">

The shield is a reminder, not a lock: you can still change a shielded king's
life (for a spell, say), since tables differ on what a shield stops. The Kings
rules sheet lists the points to agree on before you start.

### Tournaments

One against one: Magic, Yu-Gi-Oh, or Commander with two at a table. **The
players are the people already sitting at the tables shown on the scoreboard**:
put the names in on the Life counters tab, hide the tables that are not
playing, and the **Tournament** tab lists who is in (2 to 40 players). Then
choose:

- **Swiss rounds + top cut** — the usual store and regional format. Everybody
  plays every round against someone with a similar record (3 points a win, 1 a
  draw), nobody plays the same opponent twice, and with an odd number one
  player a round sits out with a win. After the rounds the top 2, 4 or 8 go
  into a knockout bracket (or pick **None** and the standings decide). **Usual
  number** of rounds is 3 for up to 8 players, 4 for up to 16, 5 for up to 32,
  6 above that.
- **Knockout bracket only** — for a small night. Every table plays in the
  first round; lose a match and you are out. When an odd number of winners is
  left, one of them waits a round (never the same player twice in a row).
- **Who plays whom first** — **As they sit now** makes round one the tables
  exactly as they are; **Drawn at random** keeps the players and tables but
  draws the pairings.

**Start tournament** seats round one with fresh life totals, so every match of
the round is played at once. Players scan their table's QR codes as usual.

Matches are best of three and are scored game by game: press **Game won**
beside a player each time they win a game. The score counts up (1 – 0, 1 – 1,
…) and the match is over at two wins. **End match** ends one with the score as
it stands when time runs out (level is a draw in a Swiss round; a bracket match
needs a winner). **Reset** puts a match back to 0 – 0 if the wrong button was
pressed. When every match is finished, **Start round N** seats the next one.
Ties in the standings are broken by opponents' match win percentage, then game
win percentage. **Drop** takes a player who has left out of later pairings.

<img src="docs/operator-tournament.png" alt="The Tournament tab: a Game won button for each player, the games so far, and the bracket" width="820">

Choose **Showing: Tournament** to put the pairings and standings, or the
bracket, on the scoreboard; **Life counters** brings the tables back. A match
that is being played shows each player's life total beside their name, with
the games won so far in front of it from the second game on. Finished matches
show the games won.

![The bracket on the scoreboard](docs/board-bracket.png)

**End tournament** puts everyone back at the table they started at, with fresh
life totals, so the next one can start straight away. A tournament is saved
with the matches, so closing the app does not lose it. Two-Headed Giant and
Kings have no tournament mode.

### Rules

The **Rules** tab has a one-page sheet for **Magic: Standard play**, **Magic:
Commander**, **Two-Headed Giant**, **Kings** and **Yu-Gi-Oh!**: deck building, starting a game, the turn,
winning, and tournament basics. Read it in the operator window, or press
**Show on the scoreboard** to put it on the big screen. The **Back to life
counters** button (Rules tab and Scoreboard bar) always returns the screen to
what it was showing before. Players can open the same sheets on their phone
with the **Rules** button on the counter page.

![A rules sheet on the scoreboard](docs/board-rules.png)

The sheets are short reminders written for this app, not the official rules;
the text is in `web/rules.json` if you want to change it for your store.

### The scoreboard window

Shows five matches at a time (three Commander or Two-Headed Giant tables, two
Kings tables), scaled as one piece to whatever the window or TV
is, from 720p to 4K. Each player gets a QR code linking to their own phone
counter. Low totals turn red, so a table in trouble is visible from across the
room, and a change to a life total shows beside it for a moment (**−5**,
**+2**). The top line says which game is being played and which page is
showing.

Drag the scoreboard to the TV or projector, then press **Full screen** in the
operator window (or F11, or double-click the scoreboard). Esc leaves full
screen; the arrow keys turn pages; L, T and R switch between life counters,
tournament and rules.

**Switching games changes the whole scoreboard**, backdrop included, and resets
every total to the new starting life:

![The same scoreboard in Yu-Gi-Oh mode](docs/board-yugioh.png)

### Phones

A player scans their QR code, or types the address shown under **Phone
counter**, and gets their own life total with buttons that fit the game (−5 /
−1 / +1 / +5, or −1000 / −100 / +100 / +1000 for Yu-Gi-Oh), their name, their
opponents' totals, a reset for the table and the rules. Tap the number to type
an exact total. In Commander the page also counts commander damage from each
opponent; in Two-Headed Giant it shows the team's shared life; in Kings it
shows whether you are a king or a lord, your team, and whether each king is
shielded. Phones must be on the same Wi-Fi as the PC.

The pages look like the app and show its version at the bottom.

**Each phone keeps its seat.** The first phone to open a seat's code takes
that seat. From then on only the phones holding that table's seats (and the
PC) can change it: anyone else who opens the code can watch the scores but not
change them. The operator window lists the phones at the picked table under
**PHONES**; **Free** takes a seat back, for when someone switched phones or a
stranger scanned the code first. The freed phone is told, and the next phone
that opens the seat's code keeps it. Seats are freed for everyone when the
people at the tables change: a new tournament round, the end of a tournament,
or **Reset everything**. A table no phone has opened stays open to all, as
before.

### A second screen in a browser

`http://<pc-address>:8080/` is the scoreboard as a web page, for a second
screen driven by another computer. It follows the app's scoreboard window:
the same page of life counters, the tournament or the rules sheet, whichever
is showing. It only shows; matches are run from the app and the phones (the old
web operator page is gone). It needs no internet: fonts and QR codes come from
the app.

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
runs and version tags; a pushed tag does not publish a release by itself. To
publish one, run the workflow by hand (**Actions > Build Windows installer > Run
workflow**) with the tag, for example `v2.2.0`, in **release_tag**: it builds
that tag and attaches Setup to a new release.

### Building the Microsoft Store package

```powershell
./scripts/build_msix.ps1
```

Its defaults are the package identity Partner Center gives TCG GameNight under
**Product identity** (Name `NDTech.TCGGameNight`, Publisher
`CN=61E336C2-07FA-443B-A895-705E8A172A4A`, publisher display name `ND Tech`; Store ID
`9NF4CK8J96RC`). It publishes the app on its own (it leaves `dist/app`
alone), packs it with the manifest and pictures in `installer/msix/`, and writes
`dist/msix/TCG_GameNight_<version>.msix`, unsigned: the Store signs it. Microsoft's
packing tools come from NuGet the first time, so the Windows SDK is not needed.
The package declares its own firewall rule. Windows cannot limit a packaged rule
to the local subnet, so the app itself turns away anything not on the PC's own
networks. Installed from the Store, the app keeps its matches in its own
storage, but finds a save file the Setup version left behind and carries on with
it. Uninstall the Setup version first: both use port 8080.

See `store/SUBMIT.md` for the submission itself.

### Before a release

The **Clean PC test** workflow runs `scripts/test_clean_pc.ps1` on a fresh
Windows virtual machine: it installs Setup, starts the app as a standard user,
checks the firewall rule and the web server and uninstalls; upgrades the last
release called MTG Display (2.2.2) and checks its shortcuts and firewall rule
were replaced; then installs the Store package (signed with a throwaway
certificate), checks it picks up the Setup version's matches, and removes it. It
runs on every push to a branch other than `main`, and by hand. Still test by
hand: real phones on the Wi-Fi and a network where the firewall is managed by
policy.

---

## Troubleshooting

**Phones cannot connect, the app works on the PC**
Same Wi-Fi? Guest networks and cellular data are the usual culprits. Otherwise
rerun Setup with local-network access selected. Guest Wi-Fi client isolation or
organization firewall policy may require the network administrator.

**"Port 8080 is already in use"**
TCG GameNight is probably already running; look for it on the taskbar. To run on
another port use `--port 8090`. Hyper-V and WSL sometimes reserve port ranges —
check with `netsh interface ipv4 show excludedportrange protocol=tcp`.

**QR codes point at the wrong address**
Start with `--ip` and the PC's address on the Wi-Fi the phones use.

**SmartScreen warns about Setup**
It is unsigned. Click "More info" then "Run anyway", or build from source instead.

---

## Repo layout

| path | what it is |
| --- | --- |
| `src/MtgDisplay.Core` | match state, tournaments (pairings, standings, bracket), rules sheets, save file, LAN address ranking and the small web server for phones and OBS (no UI) |
| `src/MtgDisplay.App` | the Windows app (WPF): operator window, scoreboard window, QR codes |
| `tests/MtgDisplay.Tests` | tests for the state rules, the save file and every web route |
| `tests/MtgDisplay.App.Tests` | tests that press the operator window's buttons and check the matches and the scoreboard |
| `web/` | pages served to phones and browsers: `match.*` is the phone counter (`/match/<n>/player/<1–6>`), `index.html` + `script.js` the web-page scoreboard, `rules.*` the rules sheets (`rules.json` is their text), `Pictures/` the two backdrops. Carried inside the exe |
| `installer/MTG_Display.iss` | setup, shortcuts, firewall rule and uninstall |
| `installer/msix/` | the Microsoft Store package: `AppxManifest.xml` (with its firewall rule), the tile pictures in `Assets/`, `priconfig.xml`, and `SdkTools.csproj`, which fetches Microsoft's packing tools |
| `scripts/build_windows.ps1` | tests, application and installer build |
| `scripts/build_msix.ps1` | the Store package (see below) |
| `Icons/App.ico` | the app icon, drawn by `scripts/make_icon.ps1`; `scripts/make_msix_assets.ps1` draws the Store pictures from it |
| `store/` | the Microsoft Store listing text and how to submit |
| `PRIVACY.md` | the privacy policy the Store listing links to |
| `release-notes/` | notes for a release, `<version>.md`; the release workflow puts them first on the release page |
| `Directory.Build.props` | version and compiler settings for all projects |

The JSON that phones and OBS read (`lifeMode`, `matches[title, hidden,
players[name, life]]`) and the `/api/...` routes are unchanged from 1.x; keep
them that way. Newer things only add to it: in Commander a match also has
`seats` and each player `commanderDamage` and `out`; in Two-Headed Giant and
Kings a match has `seats` and `loser` (0, or the team that has lost) and each
player `team`, `out` and, in Kings, `role` (`king` or `lord`) and for a king
`protected`; a running tournament adds a
`tournament` object (its pairings' `wins1` and `wins2` count up game by game
while `done` is still false); `GET /api/board` is the state plus what the
scoreboard is showing (`hideCodes` among it) and the standings (what the
web-page scoreboard reads);
`POST /api/match/<n>/commander-damage` takes `{player, from, delta}`.

Seats (since 2.3): a phone posts `/api/match/<n>/claim` with `{seat}` (1–6, or
0 for the whole-table page) and gets `{status, token}`: `yours` with a token,
or `taken`, `freed` or `reseated`. It sends the token as an `X-Seat-Token`
header. Once a phone holds a seat at a table, the routes that change that table
answer 403 to requests without one of its tokens, except from the PC itself
(OBS and scripts on the PC are not affected). `POST /api/state`, which replaces
every match, is for the PC itself only. Devices outside the PC's own local
networks get 403 for everything.

---

## License

Privacy: see [PRIVACY.md](PRIVACY.md). Nothing leaves your network.

Code is MIT licensed — see [LICENSE](LICENSE). Third-party software carried in
the app is listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).

This is an unofficial fan project. It is not affiliated with, endorsed by, or
sponsored by Wizards of the Coast or Konami. *Magic: The Gathering* and
*Yu-Gi-Oh!* are trademarks of their respective owners. The bundled background
images are original artwork.
