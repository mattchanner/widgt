window.clockStrings = {
  locale: "de-DE",
  cities: [
    { name: "Berlin", zone: "Europe/Berlin" },
    { name: "New York", zone: "America/New_York" },
    { name: "Peking", zone: "Asia/Shanghai" },
    { name: "Sydney", zone: "Australia/Sydney" },
  ],
  today: "Heute",
  tomorrow: "Morgen",
  yesterday: "Gestern",
  hoursFromYou: (h) => (h === 0 ? "Ihre Zeit" : `${h > 0 ? "+" : "−"}${Math.abs(h)} Std.`),
};
