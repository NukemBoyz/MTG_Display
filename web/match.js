// The life counter a player opens on their phone: /match/<table>/player/<seat>, or /match/<table> for the whole table.
// Everything is kept by the TCG GameNight app; this page shows it and sends the button presses.
const POLL_MS = 1000;
const CLAIM_MS = 3000;
const GAMES = {
  mtg: { name: "Magic", life: 20, steps: [5, 1] },
  commander: { name: "Commander", life: 40, steps: [5, 1] },
  giant: { name: "Two-Headed Giant", life: 30, steps: [5, 1] },
  kings: { name: "Kings", life: 20, steps: [5, 1] },
  yugioh: { name: "Yu-Gi-Oh", life: 8000, steps: [1000, 100] },
};
const LETHAL_COMMANDER_DAMAGE = 21;

const app = document.getElementById("app");
const where = readAddress();
let drawn = "";          // which layout is on screen, so the page is only rebuilt when the table changes shape
let busy = false;
let nameTimer = null;
let version = "";
// This phone's hold on the seat (see SeatLocks in the app): "yours" until a check-in says otherwise.
let lockStatus = "yours";
let memoryToken = "";
const TOKEN_KEY = where ? `mtg-seat:${where.match}:${where.seat || 0}` : "";

if (!where) {
  message("This address is not a table. Scan the QR code on the scoreboard again.");
} else {
  refresh();
  setInterval(refresh, POLL_MS);
  claim(false);
  setInterval(() => claim(false), CLAIM_MS);
  fetch("/api/board", { cache: "no-store" }).then((r) => r.json()).then((b) => { version = b.version || ""; drawn = ""; refresh(); }).catch(() => {});
}

function readAddress() {
  const parts = location.pathname.split("/").filter(Boolean);       // match / 3 / player / 2
  const match = Number(parts[1]);
  if (parts[0] !== "match" || !Number.isInteger(match) || match < 1 || match > 20) return null;
  if (parts.length < 4) return { match, seat: null };
  const seat = Number(parts[3]);
  return parts[2] === "player" && Number.isInteger(seat) && seat >= 1 && seat <= 6 ? { match, seat } : null;
}

// Team games. Two-Headed Giant: seats 1 and 2 against 3 and 4, one life total a team.
// Kings: seat 1 is a king with lords 2 and 3; seat 4 is the other king with lords 5 and 6.
function teamOf(mode, seat) {
  if (mode === "giant") return seat <= 2 ? 1 : 2;
  if (mode === "kings") return seat <= 3 ? 1 : 2;
  return 0;
}
function isKing(mode, seat) { return mode === "kings" && (seat === 1 || seat === 4); }

function el(tag, className, text) {
  const node = document.createElement(tag);
  if (className) node.className = className;
  if (text !== undefined) node.textContent = text;
  return node;
}

function message(text) {
  drawn = "";
  app.replaceChildren(el("p", "p-message", text));
}

async function refresh() {
  if (busy) return;
  busy = true;
  try {
    const response = await fetch("/api/state", { cache: "no-store" });
    if (response.ok) show(await response.json());
  } catch {
    // Keep what is on screen; the next try is a second away.
  } finally {
    busy = false;
  }
}

// The token is kept per table and seat, so a phone can hold seats at more than one table.
function storedToken() {
  try { return localStorage.getItem(TOKEN_KEY) || memoryToken; } catch { return memoryToken; }
}

function storeToken(token) {
  memoryToken = token;
  try {
    if (token) localStorage.setItem(TOKEN_KEY, token);
    else localStorage.removeItem(TOKEN_KEY);
  } catch {
    // Private browsing without storage: the token lives as long as the page.
  }
}

function headers() {
  const result = { "Content-Type": "application/json" };
  const token = storedToken();
  if (token) result["X-Seat-Token"] = token;
  return result;
}

// Takes the seat, or checks this phone still has it. `fresh` drops a token the scorekeeper freed and asks again.
async function claim(fresh) {
  if (fresh) storeToken("");
  try {
    const response = await fetch(`/api/match/${where.match}/claim`, {
      method: "POST",
      headers: headers(),
      body: JSON.stringify({ seat: where.seat || 0 }),
    });
    if (!response.ok) return;
    const answer = await response.json();
    if (answer.status === "yours" && answer.token) storeToken(answer.token);
    if (answer.status !== lockStatus) {
      lockStatus = answer.status;
      paintLock();
    }
  } catch {
    // The next check-in is a few seconds away.
  }
}

async function send(action, body) {
  if (lockStatus !== "yours") return;
  try {
    const response = await fetch(`/api/match/${where.match}/${action}`, {
      method: "POST",
      headers: headers(),
      body: JSON.stringify(body || {}),
    });
    if (response.ok) show(await response.json());
    else if (response.status === 403) claim(false);
  } catch {
    refresh();
  }
}

/** Shows whether this phone can change the table and, when it cannot, why and what to do. */
function paintLock() {
  const box = app.querySelector(".p-lock");
  if (!box) return;
  const held = lockStatus === "yours";
  app.classList.toggle("locked", !held);
  app.querySelectorAll(".p-card button, .p-actions .reset").forEach((b) => { b.disabled = !held; });
  app.querySelectorAll(".p-card input").forEach((i) => { i.readOnly = !held; });
  box.hidden = held;
  if (held) return;
  const seat = where.seat ? `seat ${where.seat}` : "this table";
  const text = lockStatus === "taken"
    ? `Another phone is keeping ${seat}. You can still watch the scores here. If that phone was yours, ask the scorekeeper to free the seat.`
    : lockStatus === "reseated"
      ? "The tables have changed. Scan the code for your new seat on the scoreboard."
      : `The scorekeeper freed ${seat}, so this phone can no longer change the scores.`;
  box.replaceChildren(el("p", "", text));
  if (lockStatus !== "taken") {
    const again = el("button", "btn quiet", where.seat ? `Use this phone for seat ${where.seat}` : "Use this phone for this table");
    again.type = "button";
    again.addEventListener("click", () => claim(true));
    box.append(again);
  }
}

function lifeClass(life, game) {
  return life * 2 <= game.life ? " low" : life * 2 >= game.life * 3 ? " high" : "";
}

function isOut(player, mode) {
  return mode !== "mtg" && mode !== "yugioh" && (player.out === true || player.life <= 0);
}

function show(state) {
  const mode = GAMES[state.lifeMode] ? state.lifeMode : "mtg";
  const game = GAMES[mode];
  const match = state.matches && state.matches[where.match - 1];
  if (!match || !Array.isArray(match.players)) return;
  const players = match.players;
  if (where.seat && where.seat > players.length) {
    message(`Seat ${where.seat} is not in play at table ${where.match}. This table has ${players.length} players.`);
    return;
  }

  const layout = [mode, players.length, where.seat, version].join("|");
  if (layout !== drawn) {
    build(mode, game, players.length);
    drawn = layout;
  }

  const title = /^#\d+$/.test(match.title || "") ? `Table ${where.match}` : `Table ${where.match} · ${match.title}`;
  app.querySelector(".p-title").textContent = title;
  const loser = match.loser || 0;
  players.forEach((player, index) => {
    const seat = index + 1;
    const team = teamOf(mode, seat);
    const lost = team !== 0 && loser === team, won = team !== 0 && loser !== 0 && !lost;
    const out = isOut(player, mode);
    const king = isKing(mode, seat);
    const shield = player.protected === true;

    const card = app.querySelector(`[data-card="${seat}"]`);
    if (card) {
      card.classList.toggle("out", out || lost);
      const input = card.querySelector(".p-name");
      if (document.activeElement !== input) input.value = player.name;
      const life = card.querySelector(".p-life");
      life.textContent = String(player.life);
      life.className = "p-life" + lifeClass(player.life, game);
      const role = card.querySelector(".p-role");
      if (role) {
        const mate = players[seat % 2 === 1 ? index + 1 : index - 1];
        role.textContent = mode === "giant" ? `Team life, shared with ${mate ? mate.name : "your teammate"}`
          : king ? (shield ? "♛ King · shielded by your lords" : "♛ King · open to attack")
          : "Lord · front line";
        role.classList.toggle("warn", king && !shield && !lost && !won);
      }
      const outLine = card.querySelector(".p-out");
      if (outLine) {
        outLine.hidden = !(out || lost || won);
        outLine.textContent = won ? "YOUR TEAM WINS" : lost ? "YOUR TEAM IS DEFEATED" : "OUT OF THE GAME";
        outLine.classList.toggle("win", won);
      }
      card.querySelectorAll("[data-from]").forEach((row) => {
        const from = Number(row.dataset.from);
        const taken = (player.commanderDamage || [])[from - 1] || 0;
        row.querySelector(".who").textContent = players[from - 1] ? players[from - 1].name : `Player ${from}`;
        const count = row.querySelector(".n");
        count.textContent = String(taken);
        count.classList.toggle("lethal", taken >= LETHAL_COMMANDER_DAMAGE);
      });
    }

    const row = app.querySelector(`[data-row="${seat}"]`);
    if (row) {
      row.classList.toggle("out", out || lost);
      const other = players[index + 1];
      row.querySelector(".o-name").textContent = mode === "giant" && other ? `${player.name} & ${other.name}` : (king ? "♛ " : "") + player.name;
      const note = row.querySelector(".o-note");
      note.textContent = lost ? "defeated" : out ? "out"
        : king ? (shield ? "king · shielded by the lords" : "king · open to attack")
        : mode === "kings" ? "lord" : mode === "giant" ? "shared life" : "";
      note.hidden = note.textContent === "";
      const life = row.querySelector(".o-life");
      life.textContent = String(player.life);
      life.className = "o-life" + lifeClass(player.life, game);
    }
  });
}

/** Builds the page for this game and table size. Text and numbers are filled in by show(). */
function build(mode, game, seats) {
  const [big, small] = game.steps;
  const all = Array.from({ length: seats }, (_, i) => i + 1);
  const teams = mode === "giant" || mode === "kings";
  const mine = where.seat ? [where.seat] : all;
  const parts = [];

  const head = el("header", "p-head");
  head.append(el("div", "p-title", `Table ${where.match}`), el("div", "p-game", game.name));
  parts.push(head);
  const lock = el("div", "p-lock");
  lock.hidden = true;
  parts.push(lock);

  for (const seat of mine) {
    const card = el("section", "p-card" + (teams ? ` team${teamOf(mode, seat)}` : ""));
    card.dataset.card = String(seat);
    card.append(el("div", "p-label", where.seat ? "Your name" : `Player ${seat}`));
    const name = el("input", "p-name");
    name.type = "text";
    name.maxLength = 25;
    name.autocomplete = "off";
    name.addEventListener("input", () => {
      clearTimeout(nameTimer);
      nameTimer = setTimeout(() => send("names", { player: seat, name: name.value }), 300);
    });
    card.append(name);
    if (teams) card.append(el("div", "p-role", ""));

    const life = el("button", "p-life", String(game.life));
    life.type = "button";
    life.title = "Tap to type an exact total";
    life.addEventListener("click", () => {
      const typed = prompt("Set the life total to:", life.textContent);
      if (typed !== null && /^-?\d{1,7}$/.test(typed.trim())) send("set-life", { player: seat, life: Number(typed.trim()) });
    });
    card.append(life);

    const steps = el("div", "p-steps");
    for (const delta of [-big, -small, small, big]) {
      const button = el("button", "btn " + (delta < 0 ? "down" : "up"), (delta < 0 ? "−" : "+") + Math.abs(delta));
      button.type = "button";
      button.addEventListener("click", () => send("adjust", { player: seat, delta }));
      steps.append(button);
    }
    card.append(steps);

    if (mode !== "mtg" && mode !== "yugioh") {
      const out = el("div", "p-out", "OUT OF THE GAME");
      out.hidden = true;
      card.append(out);
    }
    if (mode === "commander") {
      const damage = el("div", "cd");
      damage.append(el("div", "p-label", "Commander damage taken from"));
      for (let from = 1; from <= seats; from++) {
        if (from === seat) continue;
        const row = el("div", "cd-row");
        row.dataset.from = String(from);
        const minus = el("button", "btn down", "−");
        const plus = el("button", "btn up", "+");
        minus.type = plus.type = "button";
        minus.addEventListener("click", () => send("commander-damage", { player: seat, from, delta: -1 }));
        plus.addEventListener("click", () => send("commander-damage", { player: seat, from, delta: 1 }));
        row.append(el("div", "who", `Player ${from}`), minus, el("div", "n", "0"), plus);
        damage.append(row);
      }
      card.append(damage);
    }
    parts.push(card);
  }

  // The other players at the table, with small buttons for when someone keeps score for a friend.
  function others(label, list) {
    if (!list.length) return;
    const box = el("section", "p-card");
    box.append(el("div", "p-label", label));
    for (const seat of list) {
      const row = el("div", "o-row" + (teams ? ` team${teamOf(mode, seat)}` : ""));
      row.dataset.row = String(seat);
      const minus = el("button", "btn down", "−");
      const plus = el("button", "btn up", "+");
      minus.type = plus.type = "button";
      minus.title = `−${small}`;
      plus.title = `+${small}`;
      minus.addEventListener("click", () => send("adjust", { player: seat, delta: -small }));
      plus.addEventListener("click", () => send("adjust", { player: seat, delta: small }));
      const who = el("div", "o-who");
      who.append(el("div", "o-name", `Player ${seat}`), el("div", "o-note", ""));
      row.append(who, el("div", "o-life", String(game.life)), minus, plus);
      box.append(row);
    }
    parts.push(box);
  }

  if (where.seat) {
    const rest = all.filter((s) => s !== where.seat);
    const myTeam = teamOf(mode, where.seat);
    if (mode === "giant") {
      // The teammate shares your total; the other team is one line.
      others("Other team", [myTeam === 1 ? 3 : 1]);
    } else if (mode === "kings") {
      others("Your team", rest.filter((s) => teamOf(mode, s) === myTeam));
      others("Other team", rest.filter((s) => teamOf(mode, s) !== myTeam));
    } else {
      others(rest.length === 1 ? "Opponent" : "Opponents", rest);
    }
  }

  const actions = el("div", "p-actions");
  const reset = el("button", "btn quiet reset", "Reset table");
  reset.type = "button";
  reset.addEventListener("click", () => {
    if (confirm(`Set every player at this table back to ${game.life}?`)) send("reset");
  });
  const full = el("button", "btn quiet", "Full screen");
  full.type = "button";
  full.addEventListener("click", () => {
    if (document.fullscreenElement) document.exitFullscreen().catch(() => {});
    else if (document.documentElement.requestFullscreen) document.documentElement.requestFullscreen().catch(() => {});
  });
  const rules = el("a", "btn quiet", "Rules");
  rules.href = `/rules.html?sheet=${mode}`;
  rules.style.cssText = "display:flex;align-items:center;justify-content:center;text-decoration:none";
  actions.append(reset, full, rules);
  parts.push(actions);
  parts.push(el("footer", "p-foot", version ? `TCG GameNight ${version}` : "TCG GameNight"));
  app.replaceChildren(...parts);
  paintLock();
}
