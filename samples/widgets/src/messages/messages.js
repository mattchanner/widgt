// Shows every pub/sub message on the page (a subscription to "*") and sends messages of your own. On a host that
// lets widgets resize, it grows with its log, up to 480px tall.
(function () {
  "use strict";

  const maxEntries = 100;
  const log = document.getElementById("log");
  const empty = document.getElementById("empty");
  const form = document.getElementById("send");
  const topicInput = document.getElementById("topic");
  const dataInput = document.getElementById("data");
  const topicList = document.getElementById("topics");
  const seenTopics = new Set();
  const pubsub = window.widgt && window.widgt.pubsub;
  const host = window.widgt && window.widgt.host;
  const maxHeight = 480;
  let askedFor = 0;

  /** Asks the host for room to show the whole log, up to maxHeight; a host that says no leaves it scrolling. */
  function grow() {
    if (!host) return;
    const wanted = Math.min(maxHeight, Math.ceil(window.innerHeight + log.scrollHeight - log.clientHeight));
    if (wanted <= window.innerHeight || wanted <= askedFor) return;
    askedFor = wanted;
    host.resize({ height: wanted }).catch(() => {});
  }

  function add(topic, data, from, mine) {
    const item = document.createElement("li");
    item.classList.toggle("is-mine", mine);

    const topicLabel = document.createElement("span");
    topicLabel.className = "topic";
    topicLabel.textContent = topic;

    const fromLabel = document.createElement("span");
    fromLabel.className = "from";
    fromLabel.textContent = mine ? "sent by you" : `from ${from}`;

    const time = document.createElement("time");
    time.className = "time";
    time.textContent = new Date().toLocaleTimeString([], { hour: "2-digit", minute: "2-digit", second: "2-digit" });

    const body = document.createElement("code");
    body.className = "data";
    body.textContent = JSON.stringify(data) ?? "undefined";

    item.append(topicLabel, fromLabel, time, body);
    log.append(item);
    while (log.children.length > maxEntries) log.firstElementChild.remove();
    empty.hidden = true;
    grow();
    log.scrollTop = log.scrollHeight;

    if (!seenTopics.has(topic)) {
      seenTopics.add(topic);
      const option = document.createElement("option");
      option.value = topic;
      topicList.append(option);
    }
  }

  /** The data box takes JSON ({"a": 1}, 42, true); anything that isn't JSON is sent as text. */
  function parseData(text) {
    try {
      return JSON.parse(text);
    } catch {
      return text;
    }
  }

  if (!pubsub) {
    empty.textContent = "This widget needs the http://widgt.com/pubsub feature, and a page with the Widgt pub/sub broker.";
    form.hidden = true;
    return;
  }

  pubsub.subscribe("*", (data, message) => add(message.topic, data, message.from, false));

  form.addEventListener("submit", (event) => {
    event.preventDefault();
    const topic = topicInput.value.trim();
    if (!topic || topic === "*") return;
    const data = parseData(dataInput.value);
    pubsub.publish(topic, data);
    add(topic, data, null, true);
  });
})();
