// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer
//
// The widget side of Widgt pub/sub. A widget publishes to a topic and subscribes to topics; the page hosting the
// widget (its parent window) runs the broker, which passes each message on to the other widgets subscribed to it.
//
//   widgt.pubsub.publish("life.command", "pause");
//   var unsubscribe = widgt.pubsub.subscribe("life.state", function (data, message) { ... });
//
// Subscribing to "*" receives every topic. A widget never receives its own messages. Outside a host page (the widget
// opened on its own) publishing does nothing and no messages arrive.
//
// A widget can also ask the host page for things; the host decides, and answers:
//
//   widgt.host.resize({ height: 400 }).then(function (size) { ... });   // the size the host applied
//   widgt.host.openLink("https://example.com/");
//   widgt.host.theme().then(function (theme) { ... });                 // { scheme: "light" | "dark", accent? }
//   widgt.host.request("anything", params).then(...);                  // a method the host page handles itself
(function () {
  "use strict";

  var PROTOCOL = "widgt.pubsub";
  var VERSION = 1;
  var MAX_TOPIC_LENGTH = 200;

  var hosted = window.parent !== window;
  var handlers = new Map(); // topic -> Set of handlers
  var pending = new Map(); // request id -> { resolve, reject, timer }
  var requests = 0;

  function send(message) {
    if (!hosted) return;
    message.protocol = PROTOCOL;
    message.version = VERSION;
    // The host's origin is not known to the widget, so any page embedding it receives what it publishes.
    window.parent.postMessage(message, "*");
  }

  function checkTopic(topic, allowWildcard) {
    if (typeof topic !== "string" || topic.length === 0 || topic.length > MAX_TOPIC_LENGTH) {
      throw new TypeError("A pub/sub topic must be a string of 1 to " + MAX_TOPIC_LENGTH + " characters.");
    }
    if (topic === "*" && !allowWildcard) {
      throw new TypeError("\"*\" can be subscribed to, but not published to.");
    }
  }

  function deliver(topic, data, message) {
    [topic, "*"].forEach(function (key) {
      var set = handlers.get(key);
      if (!set) return;
      Array.from(set).forEach(function (handler) {
        try {
          handler(data, message);
        } catch (error) {
          console.error("A widgt.pubsub handler for \"" + key + "\" failed:", error);
        }
      });
    });
  }

  window.addEventListener("message", function (event) {
    if (event.source !== window.parent) return;
    var message = event.data;
    if (!message || message.protocol !== PROTOCOL) return;
    if (message.type === "message" && typeof message.topic === "string") {
      deliver(message.topic, message.data, { topic: message.topic, from: message.from });
    } else if (message.type === "response" && pending.has(message.id)) {
      var waiting = pending.get(message.id);
      pending.delete(message.id);
      clearTimeout(waiting.timer);
      if (message.error) waiting.reject(new Error(String(message.error.message)));
      else waiting.resolve(message.result);
    }
  });

  /**
   * Asks the host page to do method with params (anything structured clone can copy). Resolves with the host's answer;
   * rejects with its error, after host.timeoutMs without one, or at once when the widget is not on a host page.
   */
  function request(method, params) {
    if (typeof method !== "string" || method.length === 0) {
      return Promise.reject(new TypeError("A request method must be a non-empty string."));
    }
    if (!hosted) return Promise.reject(new Error("This widget is not on a Widgt host page."));
    return new Promise(function (resolve, reject) {
      requests += 1;
      var id = requests + "-" + Math.random().toString(36).slice(2);
      var timer = setTimeout(function () {
        pending.delete(id);
        reject(new Error("The host did not answer " + method + "."));
      }, host.timeoutMs);
      pending.set(id, { resolve: resolve, reject: reject, timer: timer });
      send({ type: "request", id: id, method: method, params: params });
    });
  }

  /** Sends data (anything structured clone can copy) to every other widget subscribed to topic. */
  function publish(topic, data) {
    checkTopic(topic, false);
    send({ type: "publish", topic: topic, data: data });
  }

  /** Calls handler(data, { topic, from }) for each message on topic, or on every topic for "*". Returns an unsubscribe function. */
  function subscribe(topic, handler) {
    checkTopic(topic, true);
    if (typeof handler !== "function") throw new TypeError("handler must be a function.");

    var set = handlers.get(topic);
    if (!set) {
      set = new Set();
      handlers.set(topic, set);
      send({ type: "subscribe", topic: topic });
    }
    set.add(handler);

    return function unsubscribe() {
      if (!set.delete(handler) || set.size > 0) return;
      handlers.delete(topic);
      send({ type: "unsubscribe", topic: topic });
    };
  }

  // A new page in this frame starts with no subscriptions, whatever the previous page had.
  send({ type: "hello" });

  var host = {
    request: request,
    /** Asks for the frame to be resized; resolves with the size the host applied, { width, height }. */
    resize: function (size) {
      return request("resize", { width: size && size.width, height: size && size.height });
    },
    /** Asks the host to open an http or https link, in a new tab. */
    openLink: function (url) {
      return request("openLink", { url: url }).then(function () {});
    },
    /** Asks for the host's theme: { scheme: "light" | "dark", accent? }. Topic "host.theme" carries each change. */
    theme: function () {
      return request("theme");
    },
    /** How long to wait for an answer, in milliseconds. Tests shorten it; widgets shouldn't need to. */
    timeoutMs: 10000,
  };

  window.widgt = window.widgt || {};
  window.widgt.pubsub = { publish: publish, subscribe: subscribe };
  window.widgt.host = host;
})();
