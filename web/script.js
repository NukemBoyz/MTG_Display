// The web-page scoreboard. It follows the MTG Display app: whatever the app's scoreboard window is showing (life
// counters and their page, the tournament, or a rules sheet) is drawn here too, for a second screen run by another
// computer. It only shows; matches are changed in the app and on the phones.
const POLL_MS = 1000;
const STAGE_W = 1920, STAGE_H = 1080, AREA_W = 1840, AREA_H = 930;
const START = { mtg: 20, commander: 40, giant: 30, kings: 20, yugioh: 8000 };
const TEAM_COLORS = ["#4C8DFF", "#FF5B66"];      // the first team (on top) is blue, the second red
const ACCENTS = ["#4C8DFF", "#FF5B66", "#39C36C", "#FF9A3D", "#A77BFF"];

const stage = document.getElementById("stage");
const body = document.getElementById("body");
const headText = document.getElementById("headText");
const stageText = document.getElementById("stageText");
const hint = document.getElementById("hint");
let drawn = "";
let rules = null;
let failures = 0;

function fitStage() {
  const scale = Math.min(innerWidth / STAGE_W, innerHeight / STAGE_H);
  stage.style.transform = `translate(-50%, -50%) scale(${scale})`;
}
addEventListener("resize", fitStage);
fitStage();

fetch("/rules.json", { cache: "no-store" }).then((r) => r.json()).then((data) => { rules = data; drawn = ""; }).catch(() => {});
poll();
setInterval(poll, POLL_MS);

async function poll() {
  try {
    const response = await fetch("/api/board", { cache: "no-store" });
    if (!response.ok) throw new Error("no board");
    failures = 0;
    hint.textContent = "F11 for full screen";
    render(await response.json());
  } catch {
    if (++failures >= 3) hint.textContent = "Reconnecting to MTG Display…";
  }
}

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function at(node, left, top, width, height) {
  node.style.left = left + "px";
  node.style.top = top + "px";
  if (width !== undefined) node.style.width = width + "px";
  if (height !== undefined) node.style.height = height + "px";
  return node;
}

function clamp(value, low, high) { return Math.max(low, Math.min(high, value)); }

function render(board) {
  const state = board.state, display = board.display, t = state.tournament || null;
  const key = JSON.stringify([display, state.lifeMode, state.matches, t, board.standings, board.version, Boolean(rules)]);
  if (key === drawn) return;
  drawn = key;

  document.body.style.backgroundImage = `url(/Pictures/${state.lifeMode === "yugioh" ? "YuGiOh" : "MTG"}.png)`;
  document.getElementById("version").textContent = board.version ? `MTG Display ${board.version}` : "";
  const names = new Map((t ? t.players : []).map((p) => [p.id, p.name]));
  const nameOf = (id) => (id ? names.get(id) || "?" : "");
  const stageName = !t ? "" : t.phase === "done" ? "CHAMPION: " + nameOf(t.champion).toUpperCase() : (t.stage || "").toUpperCase();

  body.replaceChildren();
  if (display.view === "rules") {
    const sheet = rules && (rules.sheets.find((s) => s.id === display.rules) || rules.sheets[0]);
    headText.textContent = sheet ? sheet.title.toUpperCase() : "RULES";
    stageText.textContent = "";
    if (sheet) drawRules(sheet);
  } else if (display.view === "tournament" && t) {
    headText.textContent = (t.name || "").toUpperCase();
    stageText.textContent = stageName;
    if (t.bracket && t.bracket.length) drawBracket(t, nameOf);
    else drawSwiss(t, board.standings || [], nameOf);
  } else {
    headText.textContent = display.pageCount > 1 ? `PAGE ${display.page + 1} OF ${display.pageCount}` : "";
    stageText.textContent = stageName;
    drawLife(state, display.pageMatches || []);
  }
}

// ---------------------------------------------------------------- life counters

function drawLife(state, matches) {
  if (!matches.length) {
    const empty = el("div", "b-empty");
    empty.append(el("div", "", "No matches on the scoreboard."));
    body.append(empty);
    return;
  }
  if (state.lifeMode === "kings" || state.lifeMode === "giant") {
    drawTeams(state, matches);
    return;
  }
  const commander = state.lifeMode === "commander";
  const start = START[state.lifeMode] || 20;
  const width = Math.min(commander ? 760 : 520, (STAGE_W - 42) / matches.length - 18);
  const cards = el("div", "cards");
  for (const index of matches) {
    const match = state.matches[index];
    const accent = ACCENTS[index % ACCENTS.length];
    const card = el("div", "card b-card" + (commander ? "" : " duel"));
    card.style.width = width + "px";
    const stripe = el("div", "stripe");
    stripe.style.background = `linear-gradient(90deg, ${accent}, transparent 90%)`;
    card.append(stripe, el("div", "title", match.title));
    const players = el("div", "players");
    players.style.gridTemplateColumns = commander ? "1fr 1fr" : "1fr";
    players.style.gridAutoRows = "1fr";
    match.players.forEach((player, seat) => {
      const out = commander && (player.out === true || player.life <= 0);
      const box = el("div", "pl" + (out ? " out" : ""));
      box.append(el("div", "name", player.name));
      const life = el("div", "life" + (player.life * 2 <= start ? " low" : player.life * 2 >= start * 3 ? " high" : ""));
      life.append(el("span", "", String(player.life)));
      box.append(life);
      const scan = el("div", "scan");
      const qr = el("img");
      qr.src = `/qr/match/${index + 1}/player/${seat + 1}.svg`;
      qr.alt = "";
      qr.width = qr.height = commander ? 92 : 132;
      qr.style.borderColor = accent;
      scan.append(qr);
      if (commander) {
        const taken = (player.commanderDamage || [])
          .map((damage, from) => (damage > 0 && from !== seat && match.players[from] ? `${match.players[from].name} ${damage}` : null))
          .filter(Boolean);
        if (out) scan.append(el("div", "detail", "OUT"));
        else if (taken.length) scan.append(el("div", "detail", "Cmd damage\n" + taken.join("\n")));
      } else {
        const words = el("div");
        words.append("Scan to keep", el("br"), "score on", el("br"), "your phone");
        scan.append(words);
      }
      box.append(scan);
      players.append(box);
    });
    card.append(players);
    cards.append(card);
  }
  body.append(cards);
  fitLife(cards);
}

/** The life totals as large as their space allows (the app does this with a Viewbox). */
function fitLife(root) {
  for (const life of root.querySelectorAll(".life")) {
    const number = life.firstChild;
    const size = Math.max(40, life.clientHeight * 1.12);
    life.style.fontSize = size + "px";
    const room = life.clientWidth - 28;
    if (number.offsetWidth > room) life.style.fontSize = Math.floor(size * room / number.offsetWidth) + "px";
  }
}

// ---------------------------------------------------------------- team games: Two-Headed Giant and Kings

function lifeTone(life, start) {
  return life * 2 <= start ? " low" : life * 2 >= start * 3 ? " high" : "";
}

function qrImage(table, seat, size, color) {
  const qr = el("img");
  qr.src = `/qr/match/${table + 1}/player/${seat + 1}.svg`;
  qr.alt = "";
  qr.width = qr.height = size;
  qr.style.borderColor = color;
  return qr;
}

function drawTeams(state, matches) {
  const kings = state.lifeMode === "kings";
  const start = START[state.lifeMode];
  const width = Math.min(kings ? 930 : 640, (STAGE_W - 42) / matches.length - 18);
  const cards = el("div", "cards");
  for (const index of matches) {
    const match = state.matches[index];
    const p = match.players, loser = match.loser || 0;
    const accent = ACCENTS[index % ACCENTS.length];
    const card = el("div", "card b-card team-card");
    card.style.width = width + "px";
    const stripe = el("div", "stripe");
    stripe.style.background = `linear-gradient(90deg, ${accent}, transparent 90%)`;
    card.append(stripe, el("div", "title", match.title));

    const words = loser === 0 ? (kings ? "⚔  FRONT LINE  ⚔" : "VS")
      : kings ? `♛  KING ${p[loser === 1 ? 3 : 0].name.toUpperCase()} WINS  ♛`
      : (loser === 1 ? `${p[2].name} & ${p[3].name}` : `${p[0].name} & ${p[1].name}`).toUpperCase() + " WIN";
    const middle = el("div", "t-middle" + (loser ? " won" : ""), words);

    if (kings) {
      // The first team's king above his two lords, the front line, then the other team's lords above their king.
      const tile = (seat, place) => {
        const player = p[seat], team = seat < 3 ? 1 : 2, king = seat === 0 || seat === 3;
        const lost = loser === team, won = loser !== 0 && !lost, out = player.out === true;
        const open = king && !lost && !won && player.protected !== true;
        const color = TEAM_COLORS[team - 1];
        const node = el("div", `tile ${place}` + (king ? " king" : "") + (lost || out ? " out" : ""));
        node.style.borderColor = color;
        const who = el("div", "who");
        const role = el("div", "role", king ? "♛ KING" : "LORD");
        if (!king) role.style.color = color;
        who.append(role, el("div", "name", player.name));
        const status = lost ? "DEFEATED" : out ? "OUT" : won && king ? "VICTORY" : open ? "OPEN TO ATTACK" : king ? "SHIELDED BY THE LORDS" : "";
        if (status) who.append(el("div", "status" + (open ? " warn" : won ? " gold" : ""), status));
        node.append(qrImage(index, seat, king ? 112 : 96, color), who, el("div", "num" + lifeTone(player.life, start), String(player.life)));
        return node;
      };
      const grid = el("div", "k-grid");
      grid.append(tile(0, "k-king"), tile(1, "k-left"), tile(2, "k-right"), middle, tile(4, "k-left"), tile(5, "k-right"), tile(3, "k-king"));
      card.append(grid);
    } else {
      // Two heads on top with the life they share, and the other team mirrored below.
      const team = (first, top) => {
        const number = first === 0 ? 1 : 2, color = TEAM_COLORS[number - 1];
        const block = el("div", "g-team" + (loser === number ? " out" : ""));
        block.style.borderColor = color;
        const heads = el("div", "g-heads");
        for (const seat of [first, first + 1]) {
          const head = el("div", "g-head");
          head.append(qrImage(index, seat, 96, color), el("div", "name", p[seat].name));
          heads.append(head);
        }
        const life = el("div", "life" + lifeTone(p[first].life, start));
        life.append(el("span", "", String(p[first].life)));
        if (top) block.append(heads, life); else block.append(life, heads);
        return block;
      };
      card.append(team(0, true), middle, team(2, false));
    }
    cards.append(card);
  }
  body.append(cards);
  fitLife(cards);
}

// ---------------------------------------------------------------- tournament

function panel(left, width, heading) {
  const box = at(el("div", "t-panel b-card"), 40 + left, 0, width);
  box.append(el("h2", "", heading));
  body.append(box);
  return box;
}

function drawSwiss(t, standings, nameOf) {
  const available = AREA_H - 40 - 64;
  const round = t.rounds[t.rounds.length - 1] || [];
  const rowHeight = Math.min(74, available / Math.max(1, round.length));
  const size = clamp(rowHeight * 0.5, 14, 36);
  const left = panel(0, 1070, t.phase === "done" ? "FINAL ROUND" : `ROUND ${t.rounds.length} PAIRINGS`);
  for (const p of round) {
    const bye = !p.p1 || !p.p2;
    const winner = !p.done || bye ? 0 : p.wins1 > p.wins2 ? p.p1 : p.wins2 > p.wins1 ? p.p2 : 0;
    const row = el("div", "t-row");
    row.style.cssText = `height:${rowHeight}px;font-size:${size}px;grid-template-columns:${size * 4.6}px 1fr ${size * 4.2}px 1fr`;
    const table = el("div", "table", bye ? "Bye" : `Table ${p.table}`);
    table.style.fontSize = size * 0.8 + "px";
    const one = el("div", "r" + (winner && winner === p.p1 ? " won" : ""), nameOf(p.p1 || p.p2));
    const score = el("div", "c" + (p.done ? "" : " muted"), bye ? "" : p.done ? `${p.wins1} – ${p.wins2}` : "v");
    const two = bye ? el("div", "muted", "sits out this round") : el("div", winner && winner === p.p2 ? "won" : "", nameOf(p.p2));
    if (bye) two.style.fontSize = size * 0.8 + "px";
    row.append(table, one, score, two);
    left.append(row);
  }

  const right = panel(1100, 740, "STANDINGS  ·  POINTS");
  const columns = standings.length > 16 ? 2 : 1;
  const perColumn = Math.ceil(standings.length / columns);
  const lineHeight = Math.min(58, available / Math.max(1, perColumn));
  const small = clamp(lineHeight * 0.5, 13, columns === 2 ? 24 : 30);
  const grid = el("div", "t-cols");
  grid.style.gridTemplateColumns = `repeat(${columns}, 1fr)`;
  for (let c = 0; c < columns; c++) {
    const column = el("div");
    for (const s of standings.slice(c * perColumn, (c + 1) * perColumn)) {
      const row = el("div", "t-row" + (s.dropped ? " dropped" : ""));
      row.style.cssText = `height:${lineHeight}px;font-size:${small}px;grid-template-columns:${small * 1.9}px 1fr ${small * 3.4}px ${small * 2.6}px`;
      const points = el("div", "r c", String(s.points));
      points.style.color = "var(--board-title)";
      row.append(el("div", "muted", String(s.rank)), el("div", "", s.name), el("div", "r muted", s.record), points);
      column.append(row);
    }
    grid.append(column);
  }
  right.append(grid);
}

function roundName(pairings, plural) {
  if (pairings === 1) return "FINAL";
  if (pairings === 2) return plural ? "SEMIFINALS" : "SEMIFINAL";
  if (pairings === 4) return plural ? "QUARTERFINALS" : "QUARTERFINAL";
  return "ROUND OF " + pairings * 2;
}

function drawBracket(t, nameOf) {
  const first = t.bracket[0].length;
  let rounds = 1;
  for (let n = first; n > 1; n = n / 2) rounds++;
  const top = 52, height = AREA_H - top;
  const columnWidth = AREA_W / rounds;
  const boxWidth = Math.min(480, columnWidth - 70);
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
  svg.id = "bracket-lines";
  svg.setAttribute("viewBox", `0 0 ${AREA_W} ${AREA_H}`);
  body.append(svg);

  for (let r = 0; r < rounds; r++) {
    const count = first >> r;
    const cell = height / count;
    const boxHeight = clamp(cell - 10, 20, 132);
    const x = r * columnWidth + (rounds === 1 ? (columnWidth - boxWidth) / 2 : 4);
    body.append(at(el("div", "br-label", roundName(count, count > 1)), 40 + x, 0));
    for (let i = 0; i < count; i++) {
      const middle = top + (i + 0.5) * cell;
      const p = t.bracket[r] ? t.bracket[r][i] : null;
      body.append(at(bracketBox(p, boxHeight, nameOf), 40 + x, middle - boxHeight / 2, boxWidth, boxHeight));
      if (r === rounds - 1) continue;
      const nextMiddle = top + (Math.floor(i / 2) + 0.5) * cell * 2;
      const right = x + boxWidth, nextLeft = (r + 1) * columnWidth + 4, bend = (right + nextLeft) / 2;
      const line = document.createElementNS("http://www.w3.org/2000/svg", "polyline");
      line.setAttribute("points", `${right},${middle} ${bend},${middle} ${bend},${nextMiddle} ${nextLeft},${nextMiddle}`);
      line.setAttribute("fill", "none");
      line.setAttribute("stroke", "rgba(193,150,82,0.33)");
      line.setAttribute("stroke-width", "3");
      svg.append(line);
    }
  }
}

function bracketBox(p, height, nameOf) {
  if (!p || (!p.p1 && !p.p2)) return el("div", "br-box b-card empty");
  const box = el("div", "br-box b-card");
  const bye = !p.p1 || !p.p2;
  if (height < 56) {
    box.style.fontSize = clamp(height * 0.5, 11, 22) + "px";
    box.style.padding = "0 10px";
    box.textContent = bye ? `${nameOf(p.p1)}  –  bye` : p.done ? `${nameOf(p.p1)}  ${p.wins1}–${p.wins2}  ${nameOf(p.p2)}` : `${nameOf(p.p1)}  v  ${nameOf(p.p2)}`;
    return box;
  }
  box.style.fontSize = clamp(height * 0.26, 15, 34) + "px";
  const winner = !p.done ? 0 : bye ? p.p1 : p.wins1 > p.wins2 ? p.p1 : p.p2;
  for (const [id, wins] of [[p.p1, p.wins1], [p.p2, p.wins2]]) {
    const won = id && winner === id;
    const line = el("div", "br-line" + (won ? " won" : ""));
    line.append(el("span", id ? "" : "muted", id ? nameOf(id) : "bye"));
    if (p.done && !bye) line.append(el("span", "w", String(wins)));
    box.append(line);
  }
  return box;
}

// ---------------------------------------------------------------- rules

function drawRules(sheet) {
  body.append(el("div", "r-summary", sheet.summary));
  const grid = el("div", "r-grid");
  for (const section of sheet.sections) {
    const card = el("div", "r-card b-card");
    card.append(el("h3", "", section.heading));
    const list = el("ul");
    for (const point of section.points) list.append(el("li", "", point));
    card.append(list);
    grid.append(card);
  }
  body.append(grid);
  body.append(el("div", "r-note", (rules && rules.note) || ""));
  // Shrink the whole sheet as one piece when it is taller than the screen.
  const room = STAGE_H - 76 - 54 - 64;
  if (grid.offsetHeight > room) {
    const scale = room / grid.offsetHeight;
    grid.style.transform = `scale(${scale})`;
    grid.style.left = 28 + (1864 - 1864 * scale) / 2 + "px";
  }
}
