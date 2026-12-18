// SPDX-License-Identifier: MIT
// Copyright (c) 2014-2026 Matt Channer
//
// The host side of Widgt pub/sub: a broker for a page that shows widgets in iframes. Widgets that use the
// http://widgt.com/pubsub feature post their subscriptions and messages to this page; the broker passes each message
// on to the other widgets subscribed to its topic. Nothing goes to the server.
//
//   <script src="https://widgets.example.com/widgt/_host/pubsub.js"></script>
//   const broker = WidgtPubSub.createBroker({
//     frames: () => [...],                          // optional: the iframes taking part (default: every iframe in root)
//     allow: ({ action, topic, widget }) => true,   // optional: decide who may publish or subscribe to what
//     onMessage: ({ topic, data, from }) => {},     // optional: see every message, for logging
//   });
//   broker.publish("theme", "dark");               // the page can publish...
//   broker.subscribe("life.state", (data, message) => {}); // ...and subscribe too
//
// Every iframe in the page (or in options.root) takes part. A widget is named by its frame's data-widgt attribute,
// else its title, else its URL; that name is the "from" of its messages.
(function (global) {
  "use strict";

  var PROTOCOL = "widgt.pubsub";
  var VERSION = 1;
  var MAX_TOPIC_LENGTH = 200;
  var HOST = "host";

  function isTopic(topic, allowWildcard) {
    return typeof topic === "string" && topic.length > 0 && topic.length <= MAX_TOPIC_LENGTH && (allowWildcard || topic !== "*");
  }

  /** The origin to post to a frame with: its own, unless it is sandboxed into an opaque ("null") origin. */
  function targetOrigin(frame) {
    var sandbox = frame.getAttribute("sandbox");
    if (sandbox !== null && !/(^|\s)allow-same-origin(\s|$)/.test(sandbox)) return "*";
    try {
      return new URL(frame.src, global.location.href).origin;
    } catch (error) {
      return null;
    }
  }

  function createBroker(options) {
    options = options || {};
    var root = options.root || global.document;
    var allow = options.allow || function () { return true; };
    var onMessage = options.onMessage || function () {};
    var nameOf = options.name || function (frame) {
      return frame.getAttribute("data-widgt") || frame.title || frame.src;
    };

    var subscriptions = new WeakMap(); // a frame's window -> Set of topics
    var hostHandlers = new Map(); // topic -> Set of the page's own handlers

    // options.frames lists the frames taking part, for frames a selector can't reach, such as inside shadow roots.
    var listFrames = options.frames || function () {
      return Array.prototype.slice.call(root.querySelectorAll("iframe"));
    };

    function frames() {
      return Array.prototype.slice.call(listFrames());
    }

    function frameOf(source) {
      return frames().find(function (frame) { return frame.contentWindow === source; }) || null;
    }

    function topicsOf(source) {
      var topics = subscriptions.get(source);
      if (!topics) {
        topics = new Set();
        subscriptions.set(source, topics);
      }
      return topics;
    }

    function runHostHandlers(topic, data, message) {
      [topic, "*"].forEach(function (key) {
        var set = hostHandlers.get(key);
        if (!set) return;
        Array.from(set).forEach(function (handler) {
          try {
            handler(data, message);
          } catch (error) {
            console.error("A WidgtPubSub handler for \"" + key + "\" failed:", error);
          }
        });
      });
    }

    function dispatch(topic, data, from, sourceWindow) {
      var message = { topic: topic, from: from };
      frames().forEach(function (frame) {
        var target = frame.contentWindow;
        if (!target || target === sourceWindow) return;
        var topics = subscriptions.get(target);
        if (!topics || !(topics.has(topic) || topics.has("*"))) return;
        var origin = targetOrigin(frame);
        if (origin === null) return;
        target.postMessage({ protocol: PROTOCOL, version: VERSION, type: "message", topic: topic, data: data, from: from }, origin);
      });

      if (from !== HOST) runHostHandlers(topic, data, message);
      try {
        onMessage({ topic: topic, data: data, from: from });
      } catch (error) {
        console.error("WidgtPubSub onMessage failed:", error);
      }
    }

    function receive(event) {
      var message = event.data;
      if (!message || message.protocol !== PROTOCOL || message.version !== VERSION) return;

      var frame = frameOf(event.source);
      if (!frame) return;
      var origin = targetOrigin(frame);
      // A frame that has navigated away from its widget keeps its window, but not its origin.
      if (origin === null || (origin !== "*" && event.origin !== origin)) return;

      var widget = nameOf(frame);
      var request = { action: message.type, topic: message.topic, widget: widget, frame: frame };
      switch (message.type) {
        case "hello":
          subscriptions.delete(event.source);
          break;
        case "subscribe":
          if (isTopic(message.topic, true) && allow(request)) topicsOf(event.source).add(message.topic);
          break;
        case "unsubscribe":
          if (isTopic(message.topic, true)) topicsOf(event.source).delete(message.topic);
          break;
        case "publish":
          if (isTopic(message.topic, false) && allow(request)) dispatch(message.topic, message.data, widget, event.source);
          break;
      }
    }

    global.addEventListener("message", receive);

    return {
      /** Sends data to every widget subscribed to topic. The message's "from" is "host". */
      publish: function (topic, data) {
        if (!isTopic(topic, false)) throw new TypeError("A pub/sub topic must be a string of 1 to " + MAX_TOPIC_LENGTH + " characters, and not \"*\".");
        dispatch(topic, data, HOST, null);
      },

      /** Calls handler(data, { topic, from }) for each message widgets publish on topic ("*" for all). Returns an unsubscribe function. */
      subscribe: function (topic, handler) {
        if (!isTopic(topic, true)) throw new TypeError("A pub/sub topic must be a string of 1 to " + MAX_TOPIC_LENGTH + " characters.");
        if (typeof handler !== "function") throw new TypeError("handler must be a function.");
        var set = hostHandlers.get(topic);
        if (!set) {
          set = new Set();
          hostHandlers.set(topic, set);
        }
        set.add(handler);
        return function () { set.delete(handler); };
      },

      /** Stops listening. Widgets' messages are dropped from then on. */
      dispose: function () {
        global.removeEventListener("message", receive);
        hostHandlers.clear();
      },
    };
  }

  global.WidgtPubSub = { createBroker: createBroker, protocol: PROTOCOL, version: VERSION };
})(window);
