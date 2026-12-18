// SPDX-License-Identifier: MIT
// The Widgt gallery: lists deployed widgets and keeps the list live over SignalR.
(function () {
    "use strict";

    const api = "/api/widgt";
    const list = document.getElementById("widgets");
    const template = document.getElementById("widget-card");
    const status = document.getElementById("status");
    const form = document.getElementById("deploy-form");
    const result = document.getElementById("deploy-result");

    function apiKeyHeaders() {
        const key = form.elements.apiKey.value;
        return key ? { "X-Api-Key": key } : {};
    }

    async function describeFailure(response) {
        try {
            const problem = await response.json();
            const errors = Array.isArray(problem.errors) ? problem.errors : [];
            return [problem.title, problem.detail, ...errors].filter(Boolean).join(" — ");
        } catch {
            return `${response.status} ${response.statusText}`;
        }
    }

    function render(widgets) {
        list.replaceChildren();
        if (widgets.length === 0) {
            const empty = document.createElement("p");
            empty.className = "empty";
            empty.textContent = "No widgets deployed yet.";
            list.append(empty);
            return;
        }

        for (const widget of widgets) {
            const card = template.content.firstElementChild.cloneNode(true);
            card.dataset.slug = widget.slug;
            card.querySelector(".name").textContent = widget.name || widget.id;
            card.querySelector(".meta").textContent = [widget.version && `v${widget.version}`, widget.id].filter(Boolean).join(" · ");
            card.querySelector(".description").textContent = widget.description || "";

            const icon = card.querySelector(".icon");
            if (widget.iconPath) icon.src = widget.iconPath; else icon.remove();

            const frame = card.querySelector(".frame");
            frame.title = widget.name || widget.id;
            if (widget.startFilePath) frame.src = widget.startFilePath;
            if (widget.width) frame.style.width = `${widget.width}px`;
            if (widget.height) frame.style.height = `${widget.height}px`;

            card.querySelector(".open").href = widget.startFilePath || "#";
            card.querySelector(".remove").addEventListener("click", () => remove(widget));
            card.querySelector(".rollback").addEventListener("click", () => rollback(widget));
            list.append(card);
        }
    }

    async function refresh() {
        const response = await fetch(api, { headers: { "Accept": "application/json" } });
        if (response.ok) render(await response.json());
    }

    async function remove(widget) {
        if (!window.confirm(`Remove ${widget.name || widget.id}?`)) return;
        const response = await fetch(`${api}/${encodeURIComponent(widget.slug)}`, { method: "DELETE", headers: apiKeyHeaders() });
        result.textContent = response.ok ? `Removed ${widget.slug}.` : await describeFailure(response);
    }

    async function rollback(widget) {
        const response = await fetch(`${api}/${encodeURIComponent(widget.slug)}/rollback`, { method: "POST", headers: apiKeyHeaders() });
        result.textContent = response.ok ? `Rolled back ${widget.slug}.` : await describeFailure(response);
    }

    form.addEventListener("submit", async (event) => {
        event.preventDefault();
        const body = new FormData();
        body.append("widget", form.elements.widget.files[0]);
        result.textContent = "Deploying…";

        const response = await fetch(api, { method: "POST", body, headers: apiKeyHeaders() });
        if (response.ok) {
            const deployed = await response.json();
            const warnings = deployed.warnings.length ? ` Warnings: ${deployed.warnings.join(" ")}` : "";
            result.textContent = `Deployed ${deployed.widget.slug}.${warnings}`;
            form.reset();
        } else {
            result.textContent = await describeFailure(response);
        }
    });

    const connection = new signalR.HubConnectionBuilder().withUrl("/hubs/widgt").withAutomaticReconnect().build();
    connection.on("WidgetDeployed", refresh);
    connection.on("WidgetUndeployed", refresh);
    connection.onreconnecting(() => { status.textContent = "reconnecting…"; });
    connection.onreconnected(() => { status.textContent = "live"; refresh(); });
    connection.start()
        .then(() => { status.textContent = "live"; })
        .catch(() => { status.textContent = "offline"; });

    refresh();
})();
