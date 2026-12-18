// Conway's Game of Life on a wrapping grid. With the pub/sub feature it publishes life.state and obeys life.command
// ("play", "pause", "step", "random" or "clear") from other widgets on the page. It follows the host page's theme:
// light or dark, with the cells in the host's accent colour.
(function () {
  "use strict";

  const cellSize = 10;
  const canvas = document.getElementById("board");
  const context = canvas.getContext("2d");
  const playButton = document.getElementById("play");
  const generationLabel = document.getElementById("generation");
  const style = getComputedStyle(document.documentElement);
  const colour = (name) => style.getPropertyValue(name).trim();

  let columns = 0, rows = 0, cells = new Uint8Array(0), generation = 0, timer = null;

  const pubsub = window.widgt && window.widgt.pubsub;
  function publishState() {
    if (!pubsub) return;
    let alive = 0;
    for (let i = 0; i < cells.length; i++) alive += cells[i];
    pubsub.publish("life.state", { playing: timer !== null, generation, alive });
  }

  function resize() {
    const ratio = window.devicePixelRatio || 1;
    const width = canvas.clientWidth, height = canvas.clientHeight;
    canvas.width = width * ratio;
    canvas.height = height * ratio;
    context.setTransform(ratio, 0, 0, ratio, 0, 0);

    const newColumns = Math.max(1, Math.floor(width / cellSize));
    const newRows = Math.max(1, Math.floor(height / cellSize));
    const next = new Uint8Array(newColumns * newRows);
    for (let y = 0; y < Math.min(rows, newRows); y++) {
      for (let x = 0; x < Math.min(columns, newColumns); x++) next[y * newColumns + x] = cells[y * columns + x];
    }

    columns = newColumns; rows = newRows; cells = next;
    draw();
  }

  function draw() {
    context.fillStyle = colour("--background");
    context.fillRect(0, 0, canvas.clientWidth, canvas.clientHeight);
    context.fillStyle = colour("--grid");
    for (let y = 0; y < rows; y++) {
      for (let x = 0; x < columns; x++) context.fillRect(x * cellSize + 4, y * cellSize + 4, 2, 2);
    }

    context.fillStyle = colour("--cell");
    for (let y = 0; y < rows; y++) {
      for (let x = 0; x < columns; x++) {
        if (cells[y * columns + x]) context.fillRect(x * cellSize + 1, y * cellSize + 1, cellSize - 2, cellSize - 2);
      }
    }

    generationLabel.textContent = `Gen ${generation}`;
  }

  function step() {
    const next = new Uint8Array(cells.length);
    for (let y = 0; y < rows; y++) {
      for (let x = 0; x < columns; x++) {
        let neighbours = 0;
        for (let dy = -1; dy <= 1; dy++) {
          for (let dx = -1; dx <= 1; dx++) {
            if (dx || dy) neighbours += cells[((y + dy + rows) % rows) * columns + (x + dx + columns) % columns];
          }
        }

        const alive = cells[y * columns + x];
        next[y * columns + x] = neighbours === 3 || (alive && neighbours === 2) ? 1 : 0;
      }
    }

    cells = next;
    generation++;
    draw();
    if (generation % 50 === 0) publishState();
  }

  function setPlaying(playing) {
    clearInterval(timer);
    timer = playing ? setInterval(step, 90) : null;
    playButton.textContent = playing ? "Pause" : "Play";
    publishState();
  }

  function randomise() {
    for (let i = 0; i < cells.length; i++) cells[i] = Math.random() < 0.25 ? 1 : 0;
    generation = 0;
    draw();
    publishState();
  }

  // Drawing: the first cell touched decides whether the drag adds or removes cells.
  let painting = null;
  function cellAt(event) {
    const rect = canvas.getBoundingClientRect();
    const x = Math.floor((event.clientX - rect.left) / cellSize), y = Math.floor((event.clientY - rect.top) / cellSize);
    return x >= 0 && y >= 0 && x < columns && y < rows ? y * columns + x : -1;
  }

  canvas.addEventListener("pointerdown", (event) => {
    const index = cellAt(event);
    if (index < 0) return;
    painting = cells[index] ? 0 : 1;
    cells[index] = painting;
    canvas.setPointerCapture(event.pointerId);
    draw();
  });
  canvas.addEventListener("pointermove", (event) => {
    if (painting === null) return;
    const index = cellAt(event);
    if (index >= 0 && cells[index] !== painting) { cells[index] = painting; draw(); }
  });
  canvas.addEventListener("pointerup", () => { painting = null; });

  playButton.addEventListener("click", () => setPlaying(timer === null));
  document.getElementById("step").addEventListener("click", () => { setPlaying(false); step(); });
  document.getElementById("random").addEventListener("click", randomise);
  document.getElementById("clear").addEventListener("click", () => {
    cells.fill(0); generation = 0; draw(); setPlaying(false);
  });

  const commands = {
    play: () => setPlaying(true),
    pause: () => setPlaying(false),
    step: () => { setPlaying(false); step(); },
    random: randomise,
    clear: () => document.getElementById("clear").click(),
  };
  if (pubsub) {
    pubsub.subscribe("life.command", (command) => {
      if (Object.hasOwn(commands, command)) commands[command]();
    });
  }

  function applyTheme(theme) {
    if (!theme) return;
    const root = document.documentElement;
    root.dataset.scheme = theme.scheme === "light" ? "light" : "dark";
    if (typeof theme.accent === "string" && CSS.supports("color", theme.accent)) root.style.setProperty("--cell", theme.accent);
    else root.style.removeProperty("--cell");
    draw();
  }
  const host = window.widgt && window.widgt.host;
  // A host that doesn't answer leaves the board dark.
  if (host) host.theme().then(applyTheme, () => {});
  if (pubsub) pubsub.subscribe("host.theme", applyTheme);

  new ResizeObserver(resize).observe(canvas);
  resize();
  randomise();
  if (!window.matchMedia("(prefers-reduced-motion: reduce)").matches) setPlaying(true);
})();
