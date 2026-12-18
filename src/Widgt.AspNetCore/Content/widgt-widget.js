// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer
//
// <widgt-widget server="https://widgets.example.com" slug="example-org-widgt-life"></widgt-widget>
// Embeds a deployed widget in any page.
(function () {
  "use strict";

  if (customElements.get("widgt-widget")) return;

  class WidgtWidget extends HTMLElement {}

  customElements.define("widgt-widget", WidgtWidget);
})();
