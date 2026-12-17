// The web-page scoreboard. It follows the TCG GameNight app: whatever the app's scoreboard window is showing (life
// counters and their page, the tournament, or a rules sheet) is drawn here too, for a second screen run by another
// computer. It only shows; matches are changed in the app and on the phones.
const POLL_MS = 1000;
const STAGE_W = 1920, STAGE_H = 1080, AREA_W = 1840, AREA_H = 930;
const START = { mtg: 20, commander: 40, giant: 30, kings: 20, yugioh: 8000 };
const TEAM_COLORS = ["#4C8DFF", "#FF5B66"];      // the first team (on top) is blue, the second red
const ACCENTS = ["#4C8DFF", "#FF5B66", "#39C36C", "#FF9A3D", "#A77BFF"];

const GAME_NAMES = { mtg: "MAGIC", commander: "COMMANDER", giant: "TWO-HEADED GIANT", kings: "KINGS", yugioh: "YU-GI-OH" };
const TOP = 16;                  // the gap under the header's gold rule
const DELTA_MS = 2600;           // how long a "+3" or "−5" stays beside a life total that has just changed

const stage = document.getElementById("stage");
const body = document.getElementById("body");
const headText = document.getElementById("headText");
const stageText = document.getElementById("stageText");
const noteText = document.getElementById("noteText");
const pageText = document.getElementById("pageText");
const pips = document.getElementById("pips");
const footText = document.getElementById("footText");
const hint = document.getElementById("hint");
let drawn = "";
let seen = new Map();            // each seat on the page: its life total and the change being shown
let pageShown = null;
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
    if (++failures >= 3) hint.textContent = "Reconnecting to TCG GameNight…";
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

  // The operator can take the phone QR codes off the scoreboard.
  document.body.classList.toggle("no-codes", Boolean(display.hideCodes));

  document.body.style.backgroundImage = `url(/Pictures/${state.lifeMode === "yugioh" ? "YuGiOh" : "MTG"}.png)`;
  document.getElementById("version").textContent = board.version ? `TCG GameNight ${board.version}` : "";
  const names = new Map((t ? t.players : []).map((p) => [p.id, p.name]));
  const nameOf = (id) => (id ? names.get(id) || "?" : "");
  const stageName = !t ? "" : t.phase === "done" ? "CHAMPION: " + nameOf(t.champion).toUpperCase() : (t.stage || "").toUpperCase();

  // The header says what is on the screen; the footer, how to join in (or the small print of a rules sheet).
  body.replaceChildren();
  let head = "", stageWords = stageName, note = "", foot = "", pages = 0;
  if (display.view === "rules") {
    const sheet = rules && (rules.sheets.find((s) => s.id === display.rules) || rules.sheets[0]);
    head = sheet ? sheet.title.toUpperCase() : "RULES";
    stageWords = "";
    foot = (rules && rules.note) || "";
    if (sheet) drawRules(sheet);
  } else if (display.view === "tournament" && t) {
    head = (t.name || "").toUpperCase();
    if (t.bracket && t.bracket.length) drawBracket(t, nameOf, state);
    else drawSwiss(t, board.standings || [], nameOf, state);
  } else {
    const mode = state.lifeMode, start = START[mode] || 20;
    head = GAME_NAMES[mode] || "MAGIC";
    if (!stageName) note = mode === "yugioh" ? `${start} LIFE POINTS` : mode === "giant" ? `${start} LIFE A TEAM` : `${start} LIFE`;
    pages = display.pageCount || 0;
    const matches = display.pageMatches || [];
    if (matches.length && !display.hideCodes) foot = "Scan your code with your phone's camera to keep score from your seat";
    drawLife(state, matches, `${mode}:${display.page}`);
  }
  if (display.view !== "life") { seen = new Map(); pageShown = null; }
  headText.textContent = head;
  stageText.textContent = stageWords;
  noteText.textContent = note;
  footText.textContent = foot;
  pageText.textContent = pages > 1 ? `PAGE ${display.page + 1} OF ${pages}` : "";
  pips.replaceChildren();
  if (pages > 1 && pages <= 12) for (let i = 0; i < pages; i++) pips.append(el("i", i === display.page ? "on" : ""));
}

function fade(hex, alpha) {
  const n = parseInt(hex.slice(1), 16);
  return `rgba(${n >> 16}, ${(n >> 8) & 255}, ${n & 255}, ${alpha})`;
}

/** The frame every table is drawn in: the card, a title band in the table's colour, and the room below for the players. */
function tableCard(index, match, width, kind) {
  const accent = ACCENTS[index % ACCENTS.length];
  const card = el("div", "card b-card " + kind);
  card.style.width = width + "px";
  const head = el("div", "head");
  head.style.background = `linear-gradient(90deg, ${fade(accent, 0.33)}, ${fade(accent, 0)} 92%)`;
  const stripe = el("div", "stripe");
  stripe.style.background = `linear-gradient(90deg, ${accent}, ${fade(accent, 0.16)} 92%)`;
  head.append(stripe, el("div", "title", match.title));
  const inner = el("div", "inner");
  card.append(head, inner);
  return { card, inner, accent };
}

/**
 * The change that has just been made to a seat's life total, as a chip to put beside it: "+3", "−5". Changes that
 * follow each other count as one. Returns nothing when the total is as it was, or the seat is new on the page.
 */
function delta(next, mode, table, seat, life) {
  const key = `${mode}:${table}:${seat}`, now = Date.now(), was = seen.get(key);
  const entry = was || { life, change: 0, at: 0 };
  if (was && was.life !== life) {
    entry.change = now - entry.at < DELTA_MS ? entry.change + life - was.life : life - was.life;
    entry.at = now;
    entry.life = life;
  }
  next.set(key, entry);
  const age = now - entry.at;
  if (!entry.at || age > DELTA_MS + 600) return null;
  const chip = el("div", "delta" + (entry.change < 0 ? " loss" : ""), entry.change === 0 ? "±0" : (entry.change > 0 ? "+" : "−") + Math.abs(entry.change));
  chip.style.animationDelay = -age + "ms";      // drawn again while it is showing: carry on, do not start over
  return chip;
}

/** The cards are in: remember what they show, and let another page (or game) come in with a short fade. */
function shown(cards, next, page) {
  seen = next;
  if (pageShown !== null && page !== pageShown) cards.classList.add("turn");
  pageShown = page;
  body.append(cards);
  fitLife(cards);
  // A long table title is drawn smaller rather than cut off (the app does this with a Viewbox).
  for (const title of cards.querySelectorAll(".title")) {
    if (title.scrollWidth > title.clientWidth) title.style.fontSize = Math.max(28, Math.floor(62 * title.clientWidth / title.scrollWidth)) + "px";
  }
}

// ---------------------------------------------------------------- life counters

function drawLife(state, matches, page) {
  if (!matches.length) {
    const empty = el("div", "b-empty");
    empty.append(el("div", "", "No matches on the scoreboard."));
    body.append(empty);
    seen = new Map();
    pageShown = page;
    return;
  }
  const mode = state.lifeMode;
  if (mode === "kings" || mode === "giant") {
    drawTeams(state, matches, page);
    return;
  }
  const commander = mode === "commander";
  const start = START[mode] || 20;
  const width = Math.min(commander ? 760 : 520, (STAGE_W - 42) / matches.length - 18);
  const cards = el("div", "cards"), next = new Map();
  for (const index of matches) {
    const match = state.matches[index];
    const { card, inner, accent } = tableCard(index, match, width, commander ? "pod" : "duel");
    match.players.forEach((player, seat) => {
      const out = commander && (player.out === true || player.life <= 0);
      const box = el("div", "pl" + (out ? " out" : ""));
      box.append(el("div", "name", player.name));
      const life = el("div", "life" + lifeTone(player.life, start));
      life.append(el("span", "", String(player.life)));
      const chip = delta(next, mode, index, seat, player.life);
      if (chip) box.append(chip);              // in the corner by the name, clear of the number
      box.append(life);
      const scan = el("div", "scan");
      scan.append(qrImage(index, seat, commander ? 92 : 132, accent));
      if (commander) {
        const taken = (player.commanderDamage || [])
          .map((damage, from) => (damage > 0 && from !== seat && match.players[from] ? `${match.players[from].name} ${damage}` : null))
          .filter(Boolean);
        if (out) scan.append(el("div", "detail", "OUT"));
        else if (taken.length) scan.append(el("div", "detail", "Cmd damage\n" + taken.join("\n")));
      }
      box.append(scan);
      if (!commander && seat === 1) inner.append(el("div", "t-middle", "VS"));
      inner.append(box);
    });
    cards.append(card);
  }
  shown(cards, next, page);
}

/** The life totals as large as their space allows (the app does this with a Viewbox). */
function fitLife(root) {
  for (const life of root.querySelectorAll(".life")) {
    const number = life.firstChild;
    const size = Math.max(40, life.clientHeight * 1.1);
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

function drawTeams(state, matches, page) {
  const mode = state.lifeMode, kings = mode === "kings";
  const start = START[mode];
  const width = Math.min(kings ? 930 : 640, (STAGE_W - 42) / matches.length - 18);
  const cards = el("div", "cards"), next = new Map();
  for (const index of matches) {
    const match = state.matches[index];
    const p = match.players, loser = match.loser || 0;
    const { card, inner } = tableCard(index, match, width, "team-card");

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
        const chip = delta(next, mode, index, seat, player.life);
        if (chip) who.append(chip);
        node.append(qrImage(index, seat, king ? 112 : 96, color), who, el("div", "num" + lifeTone(player.life, start), String(player.life)));
        return node;
      };
      const grid = el("div", "k-grid");
      grid.append(tile(0, "k-king"), tile(1, "k-left"), tile(2, "k-right"), middle, tile(4, "k-left"), tile(5, "k-right"), tile(3, "k-king"));
      inner.append(grid);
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
        const chip = delta(next, mode, index, first, p[first].life);
        delta(next, mode, index, first + 1, p[first + 1].life);
        if (chip) life.append(chip);
        if (top) block.append(heads, life); else block.append(life, heads);
        return block;
      };
      inner.append(team(0, true), middle, team(2, false));
    }
    cards.append(card);
  }
  shown(cards, next, page);
}

// ---------------------------------------------------------------- tournament

/**
 * The two life totals at a pairing's table while that match is being played. Nothing for a bye, a match whose result
 * is in, or (current false) a match of an earlier round, whose table has been dealt to someone else since.
 */
// A pairing's state, in the words the app uses (Tournament.cs). A bye has one player; a match has "started" once a
// game is won, so there is a score to show while they play on.
const isBye = (p) => !p.p1 || !p.p2;
const started = (p) => p.wins1 + p.wins2 > 0;
const scored = (p) => p.done || started(p);
const winnerOf = (p) => (!p.done ? 0 : isBye(p) ? p.p1 || p.p2 : p.wins1 > p.wins2 ? p.p1 : p.wins2 > p.wins1 ? p.p2 : 0);

/** A pairing on one line: "Ava  2–1  Ben", "Ava  v  Ben" before the first game, "Ava  –  bye". */
function pairingLine(p, nameOf) {
  if (isBye(p)) return `${nameOf(p.p1)}  –  bye`;
  return scored(p) ? `${nameOf(p.p1)}  ${p.wins1}–${p.wins2}  ${nameOf(p.p2)}` : `${nameOf(p.p1)}  v  ${nameOf(p.p2)}`;
}

/** The life totals at a pairing's table while that match is being played (not a bye, a finished match or an earlier round). */
function lifeAt(state, p, current) {
  if (!current || !p || p.done || !p.p1 || !p.p2 || !p.table) return null;
  const match = state.matches[p.table - 1];
  return match ? [match.players[0].life, match.players[1].life] : null;
}

/** A life total for the tournament views: a small heart, so it is not read as games won, and the number in its usual colours. */
function lifeWords(life, start) {
  const both = el("span", "lp" + lifeTone(life, start));
  both.append(el("span", "heart", "♥︎"), String(life));
  return both;
}

function panel(left, width, heading) {
  const box = at(el("div", "t-panel b-card"), 40 + left, TOP, width);
  box.append(el("h2", "", heading));
  body.append(box);
  return box;
}

function drawSwiss(t, standings, nameOf, state) {
  const chrome = 40 + 64, available = AREA_H - chrome, cutHeight = 34;
  const round = t.rounds[t.rounds.length - 1] || [];
  const rowHeight = Math.min(92, available / Math.max(1, round.length));
  const size = clamp(rowHeight * 0.5, 14, 44);
  // With matches under way the middle of a row holds both life totals, so it is wider (four digits in Yu-Gi-Oh).
  const start = START[state.lifeMode] || 20, current = t.phase === "swiss";
  const playing = round.some((p) => lifeAt(state, p, current));
  let middle = !playing ? size * 4.2 : size * (state.lifeMode === "yugioh" ? 7.8 : 6.2);
  if (playing && round.some((p) => !p.done && started(p))) middle += size * 1.3;   // room for "1 – 1" between the life totals
  const left = panel(0, 1070, t.phase === "done" ? "FINAL ROUND" : `ROUND ${t.rounds.length} PAIRINGS`);
  for (const p of round) {
    const bye = isBye(p);
    const winner = bye ? 0 : winnerOf(p);
    const row = el("div", "t-row");
    row.style.cssText = `height:${rowHeight}px;font-size:${size}px;grid-template-columns:${size * 4.6}px 1fr ${middle}px 1fr`;
    const table = el("div", "table");
    table.append(el("span", "", bye ? "Bye" : `Table ${p.table}`));
    table.style.fontSize = size * 0.7 + "px";
    const one = el("div", "r" + (winner && winner === p.p1 ? " won" : ""), nameOf(p.p1 || p.p2));
    const lives = lifeAt(state, p, current);
    let score;
    if (lives) {
      // Being played: each player's life total beside their name, "v" between them.
      score = el("div", "lives");
      // Between them "v", or the games won so far once the first game of the match is over.
      const games = started(p);
      score.append(lifeWords(lives[0], start), el("span", "v" + (games ? " games" : ""), games ? `${p.wins1} – ${p.wins2}` : "v"), lifeWords(lives[1], start));
    } else {
      score = el("div", "c" + (scored(p) ? "" : " muted"), bye ? "" : scored(p) ? `${p.wins1} – ${p.wins2}` : "v");
    }
    const two = bye ? el("div", "muted", "sits out this round") : el("div", winner && winner === p.p2 ? "won" : "", nameOf(p.p2));
    if (bye) two.style.fontSize = size * 0.8 + "px";
    row.append(table, one, score, two);
    left.append(row);
  }

  const right = panel(1100, 740, "STANDINGS  ·  POINTS");
  const columns = standings.length > 16 ? 2 : 1;
  const perColumn = Math.ceil(standings.length / columns);
  // While the Swiss rounds are on, a line under the last place that still makes the top cut.
  const cut = t.phase === "swiss" && t.topCut > 0 && standings.length > t.topCut ? t.topCut : 0;
  const lineHeight = Math.min(68, (available - (cut ? cutHeight : 0)) / Math.max(1, perColumn));
  const small = clamp(lineHeight * 0.5, 13, columns === 2 ? 24 : 34);
  const grid = el("div", "t-cols");
  grid.style.gridTemplateColumns = `repeat(${columns}, 1fr)`;
  for (let c = 0; c < columns; c++) {
    const column = el("div");
    for (let i = c * perColumn; i < Math.min(standings.length, (c + 1) * perColumn); i++) {
      const s = standings[i];
      const row = el("div", "t-row" + (s.dropped ? " dropped" : ""));
      row.style.cssText = `height:${lineHeight}px;font-size:${small}px;grid-template-columns:${small * 1.9}px 1fr ${small * 3.4}px ${small * 2.6}px`;
      const points = el("div", "r c", String(s.points));
      points.style.color = "var(--board-title)";
      row.append(el("div", i < cut ? "rank in" : "rank muted", String(s.rank)), el("div", "", s.name), el("div", "r muted", s.record), points);
      column.append(row);
      if (i === cut - 1) column.append(el("div", "t-cut", `TOP ${cut} ADVANCE`));
    }
    grid.append(column);
  }
  right.append(grid);
  // Both panels are as tall as the longer list needs, so a small tournament is not two half-empty boxes.
  const rows = Math.max(round.length * (rowHeight + 1), perColumn * (lineHeight + 1) + (cut ? cutHeight : 0));
  left.style.height = right.style.height = Math.min(AREA_H, rows + chrome + 22) + "px";
}

function roundName(pairings, plural, players) {
  if (pairings === 1) return "FINAL";
  if (pairings === 2) return plural ? "SEMIFINALS" : "SEMIFINAL";
  if (pairings === 4) return plural ? "QUARTERFINALS" : "QUARTERFINAL";
  return "ROUND OF " + (players || pairings * 2);
}

// Which matches of a bracket round feed each match of the next (the same rule as the app): two each, in order. With
// an odd number one winner goes through without playing: the last one after the first round, then the first, in turn.
function feeders(matches, round) {
  const pairs = [];
  if (matches <= 1) return pairs;
  let i = 0;
  if (matches % 2 === 1 && round % 2 === 1) pairs.push([i++, -1]);
  for (; i + 1 < matches; i += 2) pairs.push([i, i + 1]);
  if (i < matches) pairs.push([i, -1]);
  return pairs;
}

function drawBracket(t, nameOf, state) {
  // How many matches each round has, up to the final: the rounds played so far, then the ones still to come.
  const counts = [t.bracket[0].length];
  while (counts[counts.length - 1] > 1) counts.push(Math.ceil(counts[counts.length - 1] / 2));
  const rounds = counts.length;
  const top = 52, height = AREA_H - top;
  const columnWidth = AREA_W / rounds;
  const boxWidth = Math.min(480, columnWidth - 70);
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
  svg.id = "bracket-lines";
  svg.setAttribute("viewBox", `0 0 ${AREA_W} ${AREA_H}`);
  body.append(svg);

  let before = [];
  for (let r = 0; r < rounds; r++) {
    // The first round is spread evenly; after that a match sits halfway between the two that feed it.
    const count = counts[r];
    const feed = r === 0 ? null : feeders(counts[r - 1], r - 1);
    const middles = [];
    for (let i = 0; i < count; i++)
      middles.push(!feed ? top + (i + 0.5) * height / count
        : feed[i][1] < 0 ? before[feed[i][0]] : (before[feed[i][0]] + before[feed[i][1]]) / 2);
    let gap = height;
    for (let i = 1; i < count; i++) gap = Math.min(gap, middles[i] - middles[i - 1]);
    const boxHeight = clamp(gap - 10, 20, 132);
    const x = r * columnWidth + (rounds === 1 ? (columnWidth - boxWidth) / 2 : 4);
    const players = t.bracket[r] ? t.bracket[r].reduce((n, p) => n + (p.p1 ? 1 : 0) + (p.p2 ? 1 : 0), 0) : counts[r - 1];
    body.append(at(el("div", "br-label", roundName(count, count > 1, players)), 40 + x, TOP));
    for (let i = 0; i < count; i++) {
      const p = t.bracket[r] ? t.bracket[r][i] : null;
      const lives = lifeAt(state, p, t.phase === "bracket" && r === t.bracket.length - 1);
      body.append(at(bracketBox(p, boxHeight, nameOf, lives, START[state.lifeMode] || 20), 40 + x, TOP + middles[i] - boxHeight / 2, boxWidth, boxHeight));
      if (!feed) continue;
      // An elbow from each match that feeds this one.
      const right = (r - 1) * columnWidth + 4 + boxWidth, bend = (right + x) / 2;
      for (const from of feed[i]) {
        if (from < 0) continue;
        const line = document.createElementNS("http://www.w3.org/2000/svg", "polyline");
        line.setAttribute("points", `${right},${before[from]} ${bend},${before[from]} ${bend},${middles[i]} ${x},${middles[i]}`);
        line.setAttribute("fill", "none");
        line.setAttribute("stroke", "rgba(193,150,82,0.33)");
        line.setAttribute("stroke-width", "3");
        svg.append(line);
      }
    }
    before = middles;
  }
}

function bracketBox(p, height, nameOf, lives, start) {
  if (!p || (!p.p1 && !p.p2)) return el("div", "br-box b-card empty");
  const box = el("div", "br-box b-card");
  const bye = isBye(p);
  if (height < 56) {
    // Many matches in the first round: one line each. Being played: a life total beside each name.
    box.style.fontSize = clamp(height * 0.5, 11, 22) + "px";
    box.style.padding = "0 10px";
    box.textContent = !lives ? pairingLine(p, nameOf)
      : `${nameOf(p.p1)}  ♥︎${lives[0]}  ${started(p) ? `${p.wins1}–${p.wins2}` : "v"}  ♥︎${lives[1]}  ${nameOf(p.p2)}`;
    return box;
  }
  box.style.fontSize = clamp(height * 0.26, 15, 34) + "px";
  const winner = winnerOf(p);
  for (const [id, wins, life] of [[p.p1, p.wins1, lives && lives[0]], [p.p2, p.wins2, lives && lives[1]]]) {
    const won = id && winner === id;
    const line = el("div", "br-line" + (won ? " won" : ""));
    line.append(el("span", id ? "" : "muted", id ? nameOf(id) : "bye"));
    // Beside the name: the games won once the result is in, the life total while the match is being played.
    // From the second game on, the games won so far stand in front of the life total (best of three: 1 and 0, or 1 and 1).
    if (p.done && !bye) line.append(el("span", "w", String(wins)));
    else if (lives) {
      const both = el("span", "now");
      if (started(p)) both.append(el("span", "g" + (wins > 0 ? " up" : ""), String(wins)));
      both.append(lifeWords(life, start));
      line.append(both);
    }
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
  // Shrink the whole sheet as one piece when it is taller than the screen.
  const room = body.clientHeight - 68;
  if (grid.offsetHeight > room) {
    const scale = room / grid.offsetHeight;
    grid.style.transform = `scale(${scale})`;
    grid.style.left = 28 + (1864 - 1864 * scale) / 2 + "px";
  }
}
