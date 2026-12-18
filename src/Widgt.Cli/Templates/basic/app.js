// The count is kept in the widget's preferences, so it survives a reload.
const button = document.getElementById("count");
const preferences = window.widget?.preferences;
let count = Number(preferences?.getItem("count") ?? 0);

function show() {
  button.textContent = `Clicked ${count} ${count === 1 ? "time" : "times"}`;
}

button.addEventListener("click", () => {
  count += 1;
  preferences?.setItem("count", String(count));
  show();
});

show();
