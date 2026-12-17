// Light/dark theme switching. The server renders data-bs-theme from the tx-theme cookie,
// so enhanced navigation keeps the chosen theme without a flash. The cookie holds
// "light", "dark" or "system"; "system" (or no cookie) follows the device setting.
(() => {
    const cookieName = "tx-theme";
    const device = matchMedia("(prefers-color-scheme: dark)");

    function mode() {
        const match = document.cookie.match(/(?:^|;\s*)tx-theme=(light|dark|system)/);
        return match ? match[1] : "system";
    }

    function store(value) {
        document.cookie = `${cookieName}=${value}; path=/; max-age=31536000; samesite=lax`;
    }

    function apply(theme) {
        document.documentElement.setAttribute("data-bs-theme", theme);
        document.dispatchEvent(new CustomEvent("tx-themechange", { detail: theme }));
        markChoice();
    }

    function markChoice() {
        const current = mode();
        document.querySelectorAll("[data-theme-set]").forEach(button =>
            button.setAttribute("aria-pressed", String(button.dataset.themeSet === current)));
    }

    function setMode(value) {
        store(value);
        apply(value === "system" ? (device.matches ? "dark" : "light") : value);
    }

    document.addEventListener("click", event => {
        const toggle = event.target.closest("[data-theme-toggle]");
        if (toggle) {
            setMode(document.documentElement.getAttribute("data-bs-theme") === "dark" ? "light" : "dark");
            return;
        }

        const choice = event.target.closest("[data-theme-set]");
        if (choice) setMode(choice.dataset.themeSet);
    });

    device.addEventListener("change", () => {
        if (mode() === "system") apply(device.matches ? "dark" : "light");
    });

    // With no saved choice the server renders no theme: follow the device setting.
    if (!document.documentElement.hasAttribute("data-bs-theme")) {
        apply(device.matches ? "dark" : "light");
    }

    // Settings buttons may arrive later through enhanced navigation.
    document.addEventListener("DOMContentLoaded", markChoice);
    new MutationObserver(() => {
        if (document.querySelector("[data-theme-set]:not([aria-pressed])")) markChoice();
    }).observe(document.documentElement, { childList: true, subtree: true });
})();
