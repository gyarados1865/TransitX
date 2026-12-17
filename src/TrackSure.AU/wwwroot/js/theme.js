// Light/dark theme switching. The server renders data-bs-theme from the ts-theme cookie,
// so enhanced navigation keeps the chosen theme without a flash.
(() => {
    const cookieName = "ts-theme";

    function store(theme) {
        document.cookie = `${cookieName}=${theme}; path=/; max-age=31536000; samesite=lax`;
    }

    function apply(theme) {
        document.documentElement.setAttribute("data-bs-theme", theme);
        document.dispatchEvent(new CustomEvent("ts-themechange", { detail: theme }));
    }

    document.addEventListener("click", event => {
        const toggle = event.target.closest("[data-theme-toggle]");
        if (!toggle) return;
        const next = document.documentElement.getAttribute("data-bs-theme") === "dark" ? "light" : "dark";
        store(next);
        apply(next);
    });

    // A first visit has no cookie yet: follow the device preference and remember it.
    if (!document.documentElement.hasAttribute("data-bs-theme")) {
        const preferred = matchMedia("(prefers-color-scheme: dark)").matches ? "dark" : "light";
        store(preferred);
        apply(preferred);
    }
})();
