// The rules sheets on a phone: /rules.html, or /rules.html?sheet=commander to open one directly.
(async function () {
  const tabs = document.getElementById("tabs");
  const sheetEl = document.getElementById("sheet");
  let data;
  try {
    data = await (await fetch("/rules.json", { cache: "no-store" })).json();
  } catch {
    sheetEl.textContent = "The rules could not be loaded. Check that this phone is on the same Wi-Fi as the TCG GameNight PC.";
    return;
  }
  document.getElementById("note").textContent = data.note || "";
  const wanted = new URLSearchParams(location.search).get("sheet");
  let current = data.sheets.find((s) => s.id === wanted) || data.sheets[0];

  function el(tag, text, className) {
    const node = document.createElement(tag);
    if (text) node.textContent = text;
    if (className) node.className = className;
    return node;
  }

  function draw() {
    tabs.replaceChildren(...data.sheets.map((s) => {
      const button = el("button", s.title.replace("Magic: ", ""), s === current ? "on" : "");
      button.type = "button";
      button.addEventListener("click", () => { current = s; draw(); });
      return button;
    }));
    const parts = [el("h1", current.title), el("p", current.summary, "summary")];
    for (const section of current.sections) {
      const box = el("section");
      box.append(el("h2", section.heading));
      const list = el("ul");
      for (const point of section.points) list.append(el("li", point));
      box.append(list);
      parts.push(box);
    }
    sheetEl.replaceChildren(...parts);
  }
  draw();
})();
