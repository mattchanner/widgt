// SPDX-License-Identifier: MIT
// A host application embedding Widgt widgets. It shows the four things an embedding app needs:
//   1. read the widget list from the API (cross origin, so the Widgt server must list this origin in CorsOrigins),
//   2. embed each widget in a sandboxed iframe at the size the widget declares,
//   3. follow the SignalR hub so the board updates when widgets are deployed, redeployed or removed,
//   4. run the pub/sub broker, so widgets using the http://widgt.com/pubsub feature can message each other.

const { widgtServer } = await (await fetch("config.json")).json();

const elements = {
    serverLink: document.getElementById("server-link"),
    language: document.getElementById("language"),
    connection: document.getElementById("connection"),
    catalogue: document.getElementById("catalogue"),
    activity: document.getElementById("activity"),
    board: document.getElementById("board"),
    boardEmpty: document.getElementById("board-empty"),
    details: document.getElementById("details"),
    catalogueItem: document.getElementById("catalogue-item"),
    tile: document.getElementById("tile"),
};

const storageKey = "widgt-board";
const defaultSize = { width: 300, height: 200 };

/** Widgets the server has, by slug. */
let widgets = new Map();

/** Slugs pinned to the board, in order. */
let pinned = JSON.parse(localStorage.getItem(storageKey) ?? "[]");

elements.serverLink.href = widgtServer;
elements.serverLink.textContent = new URL(widgtServer).host;
elements.language.value = localStorage.getItem(`${storageKey}-language`) ?? "";

const serverUrl = (path) => new URL(path, widgtServer).toString();

function log(message) {
    const item = document.createElement("li");
    const time = document.createElement("time");
    const now = new Date();
    time.dateTime = now.toISOString();
    time.textContent = now.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit", hourCycle: "h23" });
    item.append(time, document.createTextNode(message));
    elements.activity.prepend(item);
    while (elements.activity.children.length > 50) elements.activity.lastElementChild.remove();
}

function setConnection(state, label) {
    elements.connection.dataset.state = state;
    elements.connection.textContent = label;
}

function savePinned() {
    localStorage.setItem(storageKey, JSON.stringify(pinned));
}

async function loadWidgets() {
    const headers = { Accept: "application/json" };
    if (elements.language.value) headers["Accept-Language"] = elements.language.value;

    const response = await fetch(serverUrl("/api/widgt"), { headers });
    if (!response.ok) throw new Error(`The widget list returned ${response.status}.`);

    widgets = new Map((await response.json()).map((widget) => [widget.slug, widget]));
    renderCatalogue();
    renderBoard();
}

function displayName(widget) {
    return widget.name || widget.id;
}

function renderCatalogue() {
    elements.catalogue.replaceChildren();
    if (widgets.size === 0) {
        const empty = document.createElement("li");
        empty.className = "catalogue-empty";
        empty.textContent = "The server has no widgets yet. Deploy one from its gallery page.";
        elements.catalogue.append(empty);
        return;
    }

    // Widgets often share a name ("Hello World Example"), so show the identifier where the name alone is ambiguous.
    const nameCounts = new Map();
    for (const widget of widgets.values()) nameCounts.set(displayName(widget), (nameCounts.get(displayName(widget)) ?? 0) + 1);

    for (const widget of widgets.values()) {
        const item = elements.catalogueItem.content.firstElementChild.cloneNode(true);
        const icon = item.querySelector(".entry-icon");
        if (widget.iconPath) icon.src = serverUrl(widget.iconPath); else icon.replaceWith(placeholderIcon(widget));

        item.querySelector(".entry-name").textContent = displayName(widget);
        item.querySelector(".entry-description").textContent = nameCounts.get(displayName(widget)) > 1
            ? widget.id.replace(/^[a-z][a-z0-9+.-]*:\/\//i, "")
            : widget.description?.trim() || widget.id;

        const add = item.querySelector(".entry-add");
        const onBoard = pinned.includes(widget.slug);
        add.textContent = onBoard ? "Added" : "Add";
        add.disabled = onBoard || !widget.startFilePath;
        add.addEventListener("click", () => pin(widget.slug));
        elements.catalogue.append(item);
    }
}

function placeholderIcon(widget) {
    const span = document.createElement("span");
    span.className = "entry-icon entry-icon-placeholder";
    span.setAttribute("aria-hidden", "true");
    span.textContent = (widget.name || widget.slug).trim().charAt(0).toUpperCase() || "?";
    return span;
}

/** Builds or updates one tile per pinned slug, keeping existing frames so widgets don't restart needlessly. */
function renderBoard() {
    const existing = new Map([...elements.board.querySelectorAll(".tile")].map((tile) => [tile.dataset.slug, tile]));

    for (const slug of pinned) {
        const tile = existing.get(slug) ?? createTile(slug);
        existing.delete(slug);
        updateTile(tile);
        elements.board.append(tile);
    }

    for (const stale of existing.values()) stale.remove();
    elements.boardEmpty.hidden = pinned.length > 0;
}

function createTile(slug) {
    const tile = elements.tile.content.firstElementChild.cloneNode(true);
    tile.dataset.slug = slug;
    tile.addEventListener("click", (event) => {
        const action = event.target.closest("[data-action]")?.dataset.action;
        if (action === "reload") reloadTile(tile, "Reloaded");
        if (action === "details") showDetails(slug);
        if (action === "remove") unpin(slug);
    });
    return tile;
}

function updateTile(tile) {
    const widget = widgets.get(tile.dataset.slug);
    const frame = tile.querySelector(".tile-frame");
    const gone = tile.querySelector(".tile-gone");

    tile.classList.toggle("is-gone", !widget);
    gone.hidden = Boolean(widget);
    frame.hidden = !widget;
    tile.querySelector('[data-action="reload"]').disabled = !widget;
    tile.querySelector('[data-action="details"]').disabled = !widget;

    if (!widget) {
        tile.querySelector(".tile-name").textContent = tile.dataset.name ?? tile.dataset.slug;
        frame.removeAttribute("src");
        return;
    }

    const width = widget.width ?? defaultSize.width;
    const height = widget.height ?? defaultSize.height;
    tile.style.setProperty("--frame-width", `${width}px`);
    tile.style.setProperty("--frame-height", `${height}px`);
    tile.dataset.name = displayName(widget);
    tile.querySelector(".tile-name").textContent = displayName(widget);
    tile.querySelector(".tile-size").textContent = widget.width && widget.height
        ? `${width} × ${height}`
        : `${width} × ${height} (no size declared)`;

    frame.title = displayName(widget);
    frame.dataset.widgt = widget.slug;
    const src = frameUrl(widget);
    if (frame.dataset.src !== src) {
        frame.dataset.src = src;
        frame.src = src;
    }
}

/**
 * The widget's start page. With a language chosen, "locales/{lang}/" goes after the slug: the server then prefers that
 * language for the page and, because relative URLs keep the prefix, for every file the page loads.
 */
function frameUrl(widget) {
    const url = new URL(serverUrl(widget.startFilePath));
    const language = elements.language.value;
    if (language) {
        const marker = `/${widget.slug}/`;
        const at = url.pathname.indexOf(marker) + marker.length;
        url.pathname = `${url.pathname.slice(0, at)}locales/${encodeURIComponent(language)}/${url.pathname.slice(at)}`;
    }

    return url.toString();
}

function reloadTile(tile, reason) {
    const frame = tile.querySelector(".tile-frame");
    if (!frame.dataset.src) return;

    // Query strings are ignored by the server, so this only defeats caching of the start page.
    const url = new URL(frame.dataset.src);
    url.searchParams.set("v", Date.now().toString(36));
    frame.src = url.toString();

    tile.dataset.flash = reason;
    tile.classList.remove("is-flashing");
    void tile.offsetWidth;
    tile.classList.add("is-flashing");
}

function pin(slug) {
    if (pinned.includes(slug)) return;
    pinned.push(slug);
    savePinned();
    renderCatalogue();
    renderBoard();
    log(`Added ${displayName(widgets.get(slug))} to the board`);
}

function unpin(slug) {
    pinned = pinned.filter((s) => s !== slug);
    savePinned();
    renderCatalogue();
    renderBoard();
    log(`Removed ${widgets.has(slug) ? displayName(widgets.get(slug)) : slug} from the board`);
}

function showDetails(slug) {
    const widget = widgets.get(slug);
    if (!widget) return;

    document.getElementById("details-name").textContent = displayName(widget);
    const rows = [
        ["Identifier", widget.id],
        ["Version", widget.version],
        ["Description", widget.description?.trim()],
        ["Declared size", widget.width && widget.height ? `${widget.width} × ${widget.height} pixels` : null],
        ["Start page", frameUrl(widget)],
        ["Deployed", widget.deployedAt ? new Date(widget.deployedAt).toLocaleString() : null],
    ];

    const list = document.getElementById("details-list");
    list.replaceChildren();
    for (const [term, value] of rows) {
        if (!value) continue;
        const dt = document.createElement("dt");
        const dd = document.createElement("dd");
        dt.textContent = term;
        dd.textContent = value;
        list.append(dt, dd);
    }

    elements.details.showModal();
}

async function refresh(reason) {
    try {
        await loadWidgets();
    } catch (error) {
        log(`Could not load widgets from ${widgtServer}: ${error.message}`);
    }

    if (reason) log(reason);
}

/** Loads a classic script and waits for it. */
function loadScript(src) {
    return new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = src;
        script.onload = resolve;
        script.onerror = () => reject(new Error(`could not load ${src}`));
        document.head.append(script);
    });
}

// Pub/sub between widgets. The broker must be listening before the first frame loads, or that widget's subscriptions
// are missed. "/widgt" is the server's default Widgt:WidgetPathPrefix.
try {
    await loadScript(serverUrl("/widgt/_host/pubsub.js"));
    WidgtPubSub.createBroker({ root: elements.board });
} catch (error) {
    log(`Widgets can't message each other: ${error.message}`);
}

// Live updates. Credentials are off because the board doesn't need cookies, and the server's CORS policy doesn't
// allow them.
const hub = new signalR.HubConnectionBuilder()
    .withUrl(serverUrl("/hubs/widgt"), { withCredentials: false })
    .withAutomaticReconnect()
    .build();

hub.on("WidgetDeployed", async (id, slug) => {
    await refresh(`Deployed ${displayName(widgets.get(slug) ?? { id })}`);
    const tile = elements.board.querySelector(`.tile[data-slug="${CSS.escape(slug)}"]`);
    if (tile) reloadTile(tile, "Updated");
});

hub.on("WidgetUndeployed", (id, slug) => {
    const name = widgets.has(slug) ? displayName(widgets.get(slug)) : id;
    return refresh(`${name} was removed from the server`);
});
hub.onreconnecting(() => setConnection("connecting", "Reconnecting"));
hub.onreconnected(() => { setConnection("live", "Live"); refresh("Reconnected"); });
hub.onclose(() => setConnection("offline", "Offline"));

elements.language.addEventListener("change", () => {
    localStorage.setItem(`${storageKey}-language`, elements.language.value);
    refresh(`Showing widgets in ${elements.language.selectedOptions[0].text}`);
});

await refresh();

try {
    await hub.start();
    setConnection("live", "Live");
    log(`Following deployments on ${new URL(widgtServer).host}`);
} catch (error) {
    setConnection("offline", "Offline");
    log(`Live updates are unavailable: ${error.message}`);
}
