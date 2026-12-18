// English, the fallback. Each language in locales/{lang}/ has its own copy of this file.
window.clockStrings = {
  locale: "en-GB",
  cities: [
    { name: "London", zone: "Europe/London" },
    { name: "New York", zone: "America/New_York" },
    { name: "Tokyo", zone: "Asia/Tokyo" },
    { name: "Sydney", zone: "Australia/Sydney" },
  ],
  today: "Today",
  tomorrow: "Tomorrow",
  yesterday: "Yesterday",
  hoursFromYou: (h) => (h === 0 ? "your time" : `${h > 0 ? "+" : "−"}${Math.abs(h)} h`),
};
