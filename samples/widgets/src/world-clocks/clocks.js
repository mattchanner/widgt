// Analog clocks for the cities in the "cities" preference (see config.xml), or strings.js where there is no widget
// object, as on a static copy of the page. Text comes from strings.js, which the server picks by language.
(function () {
  "use strict";

  const strings = window.clockStrings;
  document.documentElement.lang = strings.locale;

  const container = document.getElementById("clocks");
  const template = document.getElementById("clock");

  // "London=Europe/London;Tokyo=Asia/Tokyo" from widget.preferences, skipping entries that aren't a known zone.
  function citiesFromPreferences() {
    const value = window.widget && window.widget.preferences.getItem("cities");
    if (!value) return null;
    const cities = value
      .split(";")
      .map((entry) => entry.split("="))
      .filter(([name, zone]) => name && zone && isZone(zone.trim()))
      .map(([name, zone]) => ({ name: name.trim(), zone: zone.trim() }));
    return cities.length > 0 ? cities : null;
  }

  function isZone(zone) {
    try {
      new Intl.DateTimeFormat("en", { timeZone: zone });
      return true;
    } catch {
      return false;
    }
  }

  const clocks = (citiesFromPreferences() || strings.cities).map((city) => {
    const node = template.content.firstElementChild.cloneNode(true);
    node.querySelector(".city").textContent = city.name;

    const ticks = node.querySelector(".ticks");
    for (let i = 0; i < 12; i++) {
      const tick = document.createElementNS("http://www.w3.org/2000/svg", "line");
      tick.setAttribute("y1", i % 3 === 0 ? -40 : -42);
      tick.setAttribute("y2", -45);
      tick.setAttribute("transform", `rotate(${i * 30})`);
      ticks.append(tick);
    }

    container.append(node);
    return {
      city,
      node,
      hour: node.querySelector(".hour"),
      minute: node.querySelector(".minute"),
      second: node.querySelector(".second"),
      time: node.querySelector(".time"),
      when: node.querySelector(".when"),
      parts: new Intl.DateTimeFormat("en-US", {
        timeZone: city.zone, hourCycle: "h23", year: "numeric", month: "numeric", day: "numeric",
        hour: "numeric", minute: "numeric", second: "numeric",
      }),
      display: new Intl.DateTimeFormat(strings.locale, { timeZone: city.zone, hour: "2-digit", minute: "2-digit" }),
    };
  });

  // The wall-clock time in a zone, as if it were UTC, so zones can be compared by subtraction.
  function wallClock(format, now) {
    const p = Object.fromEntries(format.formatToParts(now).map((x) => [x.type, Number(x.value)]));
    return Date.UTC(p.year, p.month - 1, p.day, p.hour, p.minute, p.second);
  }

  function tick() {
    const now = new Date();
    const local = Date.UTC(now.getFullYear(), now.getMonth(), now.getDate(), now.getHours(), now.getMinutes(), now.getSeconds());

    for (const clock of clocks) {
      const there = new Date(wallClock(clock.parts, now));
      const h = there.getUTCHours(), m = there.getUTCMinutes(), s = there.getUTCSeconds();

      clock.hour.setAttribute("transform", `rotate(${(h % 12) * 30 + m * 0.5})`);
      clock.minute.setAttribute("transform", `rotate(${m * 6 + s * 0.1})`);
      clock.second.setAttribute("transform", `rotate(${s * 6})`);
      clock.node.classList.toggle("night", h < 7 || h >= 19);

      const days = Math.round((Date.UTC(there.getUTCFullYear(), there.getUTCMonth(), there.getUTCDate()) -
        Date.UTC(now.getFullYear(), now.getMonth(), now.getDate())) / 86400000);
      const day = days > 0 ? strings.tomorrow : days < 0 ? strings.yesterday : strings.today;
      const hours = Math.round((there.getTime() - local) / 3600000);

      clock.time.textContent = clock.display.format(now);
      clock.when.textContent = `${day}, ${strings.hoursFromYou(hours)}`;
    }
  }

  tick();
  setInterval(tick, 1000);
})();
