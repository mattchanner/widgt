// SPDX-License-Identifier: MIT
// Reloads the page when the widget it belongs to is redeployed or rolled back.
(function () {
    "use strict";

    // Widget pages are served from {widgetPathPrefix}/{slug}/..., so the slug is the second path segment.
    var segments = window.location.pathname.split("/").filter(Boolean);
    var ownSlug = segments.length > 1 ? segments[1] : null;

    var connection = new signalR.HubConnectionBuilder()
        .withUrl("/hubs/widgt", { skipNegotiation: true, transport: signalR.HttpTransportType.WebSockets, withCredentials: false })
        .withAutomaticReconnect()
        .build();

    connection.on("WidgetDeployed", function (widgetId, slug) {
        if (slug === ownSlug) {
            window.location.reload();
        }
    });

    connection.start().catch(function (err) {
        console.warn("Widgt live reload could not connect:", err);
    });
})();
