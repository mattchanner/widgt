// Asks the server side "proverbs" feature for a proverb. "api/proverb" is relative to this page, so it reaches the
// feature's Smolt script on whichever server, and under whichever widget URL, this widget is deployed.
(function () {
  "use strict";

  const figure = document.getElementById("proverb");
  const text = document.getElementById("text");
  const origin = document.getElementById("origin");
  const count = document.getElementById("count");
  let current = null;

  async function next() {
    figure.classList.add("is-loading");
    try {
      const url = current === null ? "api/proverb" : `api/proverb?not=${current}`;
      const response = await fetch(url, { headers: { Accept: "application/json" } });
      if (!response.ok) throw new Error(`The server answered ${response.status}.`);

      const proverb = await response.json();
      current = proverb.index;
      text.textContent = proverb.text;
      origin.textContent = `${proverb.origin} proverb`;
      count.textContent = `${proverb.index + 1} of ${proverb.total}`;
    } catch (error) {
      text.textContent = "The proverbs feature isn't answering. Check that server side scripting is on.";
      origin.textContent = "";
      count.textContent = "";
    } finally {
      figure.classList.remove("is-loading");
    }
  }

  document.getElementById("next").addEventListener("click", next);
  next();
})();
