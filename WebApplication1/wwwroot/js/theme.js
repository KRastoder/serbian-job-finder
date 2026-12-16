(function () {
  var theme = "light";

  try {
    var stored = window.localStorage.getItem("sjf-theme");
    theme = stored === "light" || stored === "dark"
      ? stored
      : (window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light");
  } catch (error) {
    theme = "light";
  }

  document.documentElement.dataset.theme = theme;
})();
