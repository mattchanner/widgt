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
//     declarations: (widget, frame) => null,        // optional: the topics a widget declares (WidgetDto.pubSub)
//     onMessage: ({ topic, data, from }) => {},     // optional: see every message, for logging
//   });
//   broker.publish("theme", "dark");               // the page can publish...
//   broker.subscribe("life.state", (data, message) => {}); // ...and subscribe too
//   broker.handle("resize", (params, { widget, frame }) => result); // ...and answer widgets' requests
//
// Every iframe in the page (or in options.root) takes part. A widget is named by its frame's data-widgt attribute,
// else its title, else its URL; that name is the "from" of its messages.
(function (global) {
  "use strict";

  var PROTOCOL = "widgt.pubsub";
  var VERSION = 1;
  var MAX_TOPIC_LENGTH = 200;
  var HOST = "host";
  // Topics only the host page may publish on, such as host.theme: widgets can't speak for the host.
  var HOST_PREFIX = "host.";

  function isTopic(topic, allowWildcard) {
    return typeof topic === "string" && topic.length > 0 && topic.length <= MAX_TOPIC_LENGTH && (allowWildcard || topic !== "*");
  }

  /** True for an exact topic, "prefix.*" or "*": the patterns a widget may declare. */
  function isPattern(pattern) {
    if (typeof pattern !== "string" || pattern.length === 0 || /\s/.test(pattern)) return false;
    if (pattern === "*") return true;
    if (pattern.slice(-2) === ".*") return pattern.length > 2 && pattern.slice(0, -2).indexOf("*") < 0;
    return pattern.indexOf("*") < 0;
  }

  /** Whether every topic that topic (itself maybe a pattern) can match is matched by the declared pattern. */
  function covers(pattern, topic) {
    if (!isPattern(pattern)) return false;
    if (pattern === "*") return true;
    if (topic === "*") return false;
    if (pattern.slice(-2) === ".*") {
      var subject = topic.slice(-2) === ".*" ? topic.slice(0, -1) : topic;
      return subject.indexOf(pattern.slice(0, -1)) === 0;
    }
    return pattern === topic;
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
    // The topics each widget declares in its config.xml, as the server reports them. The broker can't take a widget's
    // own word for them, so the page supplies them.
    var declarationsOf = options.declarations || null;
    var warned = new Set();
    var onMessage = options.onMessage || function () {};
    var nameOf = options.name || function (frame) {
      return frame.getAttribute("data-widgt") || frame.title || frame.src;
    };

    var subscriptions = new WeakMap(); // a frame's window -> Set of topics
    var hostHandlers = new Map(); // topic -> Set of the page's own handlers
    var methods = new Map(); // request method -> the page's handler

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

    function respond(target, origin, id, outcome) {
      var response = { protocol: PROTOCOL, version: VERSION, type: "response", id: id };
      if ("error" in outcome) response.error = { message: String(outcome.error) };
      else response.result = outcome.result;
      try {
        target.postMessage(response, origin);
      } catch (error) {
        // The result could not be copied to the widget (a function, a DOM node...): say so instead.
        target.postMessage(
          { protocol: PROTOCOL, version: VERSION, type: "response", id: id, error: { message: "The host's answer could not be sent." } },
          origin
        );
      }
    }

    function answer(message, request, target, origin) {
      if (typeof message.id !== "string" || typeof message.method !== "string" || message.method.length === 0) return;
      var method = message.method;
      var handler = methods.get(method);
      if (!allow(request)) return respond(target, origin, message.id, { error: "The host refused \"" + method + "\"." });
      if (!handler) return respond(target, origin, message.id, { error: "No handler for \"" + method + "\"." });
      Promise.resolve()
        .then(function () { return handler(message.params, { widget: request.widget, frame: request.frame }); })
        .then(
          function (result) { respond(target, origin, message.id, { result: result }); },
          function (error) { respond(target, origin, message.id, { error: (error && error.message) || String(error) }); }
        );
    }

    /** Whether the widget's declared topics let it make this publish or subscribe. Refusals are logged once. */
    function declared(request) {
      if (!declarationsOf) return true;
      var declaration;
      try {
        declaration = declarationsOf(request.widget, request.frame);
      } catch (error) {
        console.error("WidgtPubSub declarations failed, so " + request.widget + " was refused:", error);
        return false;
      }
      if (!declaration || !declaration.restricted) return true;
      var publishing = request.action === "publish";
      var patterns = (publishing ? declaration.publishes : declaration.subscribes) || [];
      if (Array.prototype.some.call(patterns, function (pattern) { return covers(pattern, request.topic); })) return true;
      var key = request.widget + "\u0000" + request.action + "\u0000" + request.topic;
      if (!warned.has(key)) {
        warned.add(key);
        console.warn(
          "Widgt pub/sub: " + request.widget + " may not " + (publishing ? "publish" : "subscribe to") + " \"" +
            request.topic + "\" (not declared in config.xml)."
        );
      }
      return false;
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
      var request = { action: message.type, topic: message.topic, method: message.method, widget: widget, frame: frame };
      switch (message.type) {
        case "hello":
          subscriptions.delete(event.source);
          break;
        case "subscribe":
          if (isTopic(message.topic, true) && declared(request) && allow(request)) topicsOf(event.source).add(message.topic);
          break;
        case "unsubscribe":
          if (isTopic(message.topic, true)) topicsOf(event.source).delete(message.topic);
          break;
        case "publish":
          if (isTopic(message.topic, false) && message.topic.indexOf(HOST_PREFIX) !== 0 && declared(request) && allow(request)) {
            dispatch(message.topic, message.data, widget, event.source);
          }
          break;
        case "request":
          answer(message, request, event.source, origin);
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

      /**
       * Answers widgets' widgt.host.request(method, params) with handler(params, { widget, frame }), or the promise it
       * returns. A throw or a rejection is sent back as the error. One handler per method: handling it again replaces
       * the last. Returns a function that removes this handler.
       */
      handle: function (method, handler) {
        if (typeof method !== "string" || method.length === 0) throw new TypeError("A request method must be a non-empty string.");
        if (typeof handler !== "function") throw new TypeError("handler must be a function.");
        methods.set(method, handler);
        return function () {
          if (methods.get(method) === handler) methods.delete(method);
        };
      },

      /** Stops listening. Widgets' messages are dropped from then on. */
      dispose: function () {
        global.removeEventListener("message", receive);
        hostHandlers.clear();
        methods.clear();
      },
    };
  }

  global.WidgtPubSub = { createBroker: createBroker, protocol: PROTOCOL, version: VERSION };
})(window);
