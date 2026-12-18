window.clockStrings = {
  locale: "fr-FR",
  cities: [
    { name: "Paris", zone: "Europe/Paris" },
    { name: "Montréal", zone: "America/Toronto" },
    { name: "Tokyo", zone: "Asia/Tokyo" },
    { name: "Nouméa", zone: "Pacific/Noumea" },
  ],
  today: "Aujourd'hui",
  tomorrow: "Demain",
  yesterday: "Hier",
  hoursFromYou: (h) => (h === 0 ? "votre heure" : `${h > 0 ? "+" : "−"}${Math.abs(h)} h`),
};
