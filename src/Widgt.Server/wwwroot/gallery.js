// SPDX-License-Identifier: MIT
// The Widgt admin page: deploys dropped packages, lists widgets with their versions, rolls back and removes them, and
// keeps a live feed of changes over SignalR. Everything goes through the public REST API and hub.
(function () {
    "use strict";

    const api = "/api/widgt";
    const keyStorage = "widgt:apiKey";
    const feedLimit = 50;
    const list = document.getElementById("widgets");
    const template = document.getElementById("widget-card");
    const status = document.getElementById("status");
    const dropZone = document.getElementById("drop-zone");
    const input = document.getElementById("package-input");
    const keyField = document.getElementById("api-key");
    const keyMessage = document.getElementById("key-message");
    const results = document.getElementById("results");
    const feed = document.getElementById("feed");
    const removeDialog = document.getElementById("remove-dialog");

    // Widgets by slug, as last listed, so removals can still be named after they are gone.
    let known = new Map();
    // Slugs this page is rolling back, so their deploy event reads "Rolled back".
    const rollingBack = new Set();

    // The key lasts as long as the tab: sessionStorage, never localStorage, the URL or the console.
    try { keyField.value = sessionStorage.getItem(keyStorage) || ""; } catch { /* storage unavailable */ }
    keyField.addEventListener("input", () => {
        try { sessionStorage.setItem(keyStorage, keyField.value); } catch { /* storage unavailable */ }
        keyMessage.textContent = "";
    });

    function apiKeyHeaders() {
        return keyField.value ? { "X-Api-Key": keyField.value } : {};
    }

    function nameOf(widget) {
        return (widget && (widget.name || widget.id)) || "a widget";
    }

    // The problem's title and detail, with its errors as a list: never the raw body.
    async function describeFailure(response) {
        if (response.status === 401 || response.status === 403) {
            keyMessage.textContent = "This server needs an API key to change widgets.";
            keyField.focus();
            return { title: "Not changed: this server needs an API key.", errors: [] };
        }
        try {
            const problem = await response.json();
            const errors = Array.isArray(problem.errors) ? problem.errors.map(String) : [];
            const parts = [problem.title || `${response.status} ${response.statusText}`];
            if (problem.detail && !errors.includes(problem.detail)) parts.push(problem.detail);
            return { title: parts.map((p) => p.replace(/\.$/, "")).join(". ") + ".", errors };
        } catch {
            return { title: `${response.status} ${response.statusText}`.trim(), errors: [] };
        }
    }

    function addResult(label, text, errors = [], ok = false) {
        const item = document.createElement("li");
        item.className = ok ? "ok" : "failed";
        const name = document.createElement("strong");
        name.textContent = label;
        item.append(name, ` ${text}`);
        if (errors.length) {
            const details = document.createElement("ul");
            for (const error of errors) {
                const line = document.createElement("li");
                line.textContent = error;
                details.append(line);
            }
            item.append(details);
        }
        results.prepend(item);
        return item;
    }

    function addFeed(text) {
        const item = document.createElement("li");
        const time = document.createElement("time");
        const now = new Date();
        time.dateTime = now.toISOString();
        time.textContent = now.toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" });
        item.append(time, ` ${text}`);
        feed.prepend(item);
        while (feed.children.length > feedLimit) feed.lastElementChild.remove();
    }

    function isPackage(file) {
        return /\.(wgt|zip)$/i.test(file.name);
    }

    // One at a time, in the order given, each with its own result.
    async function deployAll(files) {
        for (const file of files) {
            if (!isPackage(file)) {
                const item = document.createElement("li");
                item.className = "failed";
                item.textContent = `Not a widget package: ${file.name}`;
                results.prepend(item);
                continue;
            }
            const pending = addResult(file.name, "Deploying…", [], true);
            const body = new FormData();
            body.append("widget", file, file.name);
            let response;
            try {
                response = await fetch(api, { method: "POST", body, headers: apiKeyHeaders() });
            } catch {
                pending.remove();
                addResult(file.name, "Could not reach the server.");
                continue;
            }
            pending.remove();
            if (response.ok) {
                const deployed = await response.json();
                addResult(file.name, `Deployed ${nameOf(deployed.widget)}.`, deployed.warnings || [], true);
            } else {
                const failure = await describeFailure(response);
                addResult(file.name, failure.title, failure.errors);
            }
        }
    }

    dropZone.addEventListener("dragover", (event) => {
        event.preventDefault();
        dropZone.classList.add("over");
    });
    dropZone.addEventListener("dragleave", () => dropZone.classList.remove("over"));
    dropZone.addEventListener("drop", (event) => {
        event.preventDefault();
        dropZone.classList.remove("over");
        // A dropped folder has no .wgt name, so it is listed and skipped like any other file that isn't a package.
        deployAll(Array.from(event.dataTransfer ? event.dataTransfer.files : []));
    });
    dropZone.addEventListener("click", () => input.click());
    dropZone.addEventListener("keydown", (event) => {
        if (event.key === "Enter" || event.key === " ") {
            event.preventDefault();
            input.click();
        }
    });
    input.addEventListener("change", () => {
        const files = Array.from(input.files);
        input.value = "";
        deployAll(files);
    });

    function render(widgets) {
        list.replaceChildren();
        if (widgets.length === 0) {
            const empty = document.createElement("p");
            empty.className = "empty";
            empty.textContent = "No widgets deployed yet. Drop a .wgt package above to deploy one.";
            list.append(empty);
            return;
        }

        for (const widget of widgets) {
            const card = template.content.firstElementChild.cloneNode(true);
            card.dataset.slug = widget.slug;
            card.querySelector(".name").textContent = nameOf(widget);
            card.querySelector(".meta").textContent = [widget.version && `Version ${widget.version}`, widget.id].filter(Boolean).join(", ");
            card.querySelector(".description").textContent = widget.description || "";

            const icon = card.querySelector(".icon");
            if (widget.iconPath) icon.src = widget.iconPath; else icon.remove();

            const frame = card.querySelector(".frame");
            frame.title = nameOf(widget);
            if (widget.startFilePath) frame.src = widget.startFilePath;
            if (widget.width) frame.style.width = `${widget.width}px`;
            if (widget.height) frame.style.height = `${widget.height}px`;

            card.querySelector(".open").href = widget.startFilePath || "#";
            card.querySelector(".remove").addEventListener("click", () => remove(widget));
            const versions = card.querySelector(".versions");
            versions.addEventListener("toggle", () => { if (versions.open) loadVersions(widget, card); });
            list.append(card);
        }
    }

    async function refresh() {
        const response = await fetch(api, { headers: { "Accept": "application/json" } });
        if (!response.ok) return;
        const widgets = await response.json();
        known = new Map(widgets.map((w) => [w.slug, w]));
        render(widgets);
    }

    async function loadVersions(widget, card) {
        const target = card.querySelector(".version-list");
        target.replaceChildren();
        const response = await fetch(`${api}/${encodeURIComponent(widget.slug)}/versions`, { headers: { "Accept": "application/json" } });
        if (!response.ok) {
            const item = document.createElement("li");
            item.textContent = (await describeFailure(response)).title;
            target.append(item);
            return;
        }
        const versions = await response.json();
        if (versions.length === 0) {
            const item = document.createElement("li");
            item.className = "hint";
            item.textContent = "No earlier versions to roll back to.";
            target.append(item);
            return;
        }
        for (const version of versions) {
            const item = document.createElement("li");
            const label = document.createElement("span");
            const replaced = new Date(version.archivedAt).toLocaleString();
            label.textContent = `Version ${version.version || "unnumbered"}, replaced ${replaced}`;
            const button = document.createElement("button");
            button.type = "button";
            button.textContent = "Roll back";
            button.setAttribute("aria-label", `Roll back to version ${version.version || "unnumbered"}, replaced ${replaced}`);
            button.addEventListener("click", () => rollback(widget, version));
            item.append(label, button);
            target.append(item);
        }
    }

    async function rollback(widget, version) {
        rollingBack.add(widget.slug);
        const response = await fetch(
            `${api}/${encodeURIComponent(widget.slug)}/rollback?versionId=${encodeURIComponent(version.versionId)}`,
            { method: "POST", headers: apiKeyHeaders() });
        if (!response.ok) {
            rollingBack.delete(widget.slug);
            const failure = await describeFailure(response);
            addResult(nameOf(widget), failure.title, failure.errors);
        }
    }

    function remove(widget) {
        document.getElementById("remove-text").textContent =
            `Remove ${nameOf(widget)}? Its files and every archived version are deleted. This can't be undone.`;
        removeDialog.returnValue = "";
        removeDialog.onclose = async () => {
            if (removeDialog.returnValue !== "remove") return;
            const response = await fetch(`${api}/${encodeURIComponent(widget.slug)}`, { method: "DELETE", headers: apiKeyHeaders() });
            if (!response.ok) {
                const failure = await describeFailure(response);
                addResult(nameOf(widget), failure.title, failure.errors);
            }
        };
        removeDialog.showModal();
    }

    async function onDeployed(widgetId, slug) {
        await refresh();
        const widget = known.get(slug) || { id: widgetId };
        addFeed(`${rollingBack.delete(slug) ? "Rolled back" : "Deployed"} ${nameOf(widget)}`);
    }

    async function onUndeployed(widgetId, slug) {
        const widget = known.get(slug) || { id: widgetId };
        await refresh();
        addFeed(`Removed ${nameOf(widget)}`);
    }

    const connection = new signalR.HubConnectionBuilder().withUrl("/hubs/widgt").withAutomaticReconnect().build();
    connection.on("WidgetDeployed", onDeployed);
    connection.on("WidgetUndeployed", onUndeployed);
    connection.onreconnecting(() => { status.textContent = "reconnecting…"; });
    connection.onreconnected(() => { status.textContent = "live"; refresh(); });
    connection.start()
        .then(() => { status.textContent = "live"; })
        .catch(() => { status.textContent = "offline"; });

    refresh();
})();
