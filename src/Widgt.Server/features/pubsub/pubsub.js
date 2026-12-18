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
(function () {
  "use strict";

  var PROTOCOL = "widgt.pubsub";
  var VERSION = 1;
  var MAX_TOPIC_LENGTH = 200;

  var hosted = window.parent !== window;
  var handlers = new Map(); // topic -> Set of handlers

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
    if (!message || message.protocol !== PROTOCOL || message.type !== "message" || typeof message.topic !== "string") return;
    deliver(message.topic, message.data, { topic: message.topic, from: message.from });
  });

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

  window.widgt = window.widgt || {};
  window.widgt.pubsub = { publish: publish, subscribe: subscribe };
})();
