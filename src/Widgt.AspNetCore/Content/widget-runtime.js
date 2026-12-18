// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer
//
// The W3C widget object (https://www.w3.org/TR/widgets-apis/). Widgt puts this script, and a JSON block with the page's
// metadata (<script type="application/json" id="widgt-widget">), first in the <head> of every widget start page, so
// window.widget exists before any of the widget's own scripts run.
//
// Preferences start from the <preference> elements in config.xml. Changes are kept in localStorage under
// "widgt:{slug}:preferences" (only the values that differ from config.xml, so a redeploy with new defaults shows them),
// or in memory for the page's lifetime when storage isn't available, such as in a sandbox without allow-same-origin.
(function () {
  "use strict";

  var block = document.getElementById("widgt-widget");
  var meta = {};
  try {
    meta = JSON.parse(block ? block.textContent : "{}") || {};
  } catch (e) {
    meta = {};
  }

  var defaults = Object.create(null);
  var readOnly = Object.create(null);
  var order = [];
  (meta.preferences || []).forEach(function (p) {
    if (!(p.name in defaults)) order.push(p.name);
    defaults[p.name] = String(p.value);
    if (p.readOnly) readOnly[p.name] = true;
  });

  var storageKey = "widgt:" + (meta.slug || "") + ":preferences";
  var storage = null;
  try {
    storage = window.localStorage;
    storage.getItem(storageKey);
  } catch (e) {
    storage = null;
  }

  // The saved changes, without read only names. Anything unreadable counts as nothing saved.
  function load() {
    var result = Object.create(null);
    if (!storage) return result;
    try {
      var saved = JSON.parse(storage.getItem(storageKey) || "{}");
      if (saved && typeof saved === "object" && !Array.isArray(saved)) {
        Object.keys(saved).forEach(function (name) {
          if (!readOnly[name]) result[name] = String(saved[name]);
        });
      }
    } catch (e) {
      // Not JSON: start again.
    }
    return result;
  }

  var overrides = load();

  // Applies one change on top of what is saved now, so other copies of this widget (in other frames or tabs) keep
  // their changes. Without storage, the change lasts as long as the page.
  function change(apply) {
    if (storage) overrides = load();
    apply(overrides);
    if (!storage) return;
    try {
      storage.setItem(storageKey, JSON.stringify(overrides));
    } catch (e) {
      // Quota or a storage that has gone away: keep the value in memory for this page.
    }
  }

  // Another copy changed something: show it here too.
  window.addEventListener("storage", function (event) {
    if (event.key === storageKey || event.key === null) overrides = load();
  });

  function names() {
    var all = order.slice();
    Object.keys(overrides).forEach(function (name) {
      if (!(name in defaults)) all.push(name);
    });
    return all;
  }

  function refuse(name) {
    throw new DOMException('The preference "' + name + '" is read only.', "NoModificationAllowedError");
  }

  var preferences = {
    get length() {
      return names().length;
    },
    key: function (index) {
      var all = names();
      return index >= 0 && index < all.length ? all[index] : null;
    },
    getItem: function (name) {
      name = String(name);
      if (name in overrides) return overrides[name];
      return name in defaults ? defaults[name] : null;
    },
    setItem: function (name, value) {
      name = String(name);
      if (readOnly[name]) refuse(name);
      value = String(value);
      change(function (o) {
        o[name] = value;
      });
    },
    removeItem: function (name) {
      name = String(name);
      if (readOnly[name]) refuse(name);
      change(function (o) {
        delete o[name];
      });
    },
    clear: function () {
      // Read only preferences are never overridden, so clearing the overrides keeps them.
      change(function (o) {
        Object.keys(o).forEach(function (name) {
          delete o[name];
        });
      });
    },
  };

  function text(name) {
    return meta[name] == null ? "" : String(meta[name]);
  }

  var widget = {};
  ["id", "version", "name", "shortName", "description", "author", "authorEmail", "authorHref"].forEach(function (name) {
    Object.defineProperty(widget, name, { value: text(name), enumerable: true });
  });
  Object.defineProperty(widget, "preferences", { value: preferences, enumerable: true });
  Object.defineProperty(widget, "width", {
    get: function () {
      return window.innerWidth;
    },
    enumerable: true,
  });
  Object.defineProperty(widget, "height", {
    get: function () {
      return window.innerHeight;
    },
    enumerable: true,
  });

  window.widget = widget;
})();
