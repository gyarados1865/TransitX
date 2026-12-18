// Small progressive enhancements shared by every page. Each handler is delegated from the
// document, so it keeps working after Blazor enhanced navigation and interactive renders.
(() => {
    const root = document.documentElement;
    const reducedMotion = matchMedia("(prefers-reduced-motion: reduce)");

    // Scroll reveal: [data-reveal] elements fade up once they enter the viewport.
    const observer = "IntersectionObserver" in window
        ? new IntersectionObserver(entries => {
            for (const entry of entries) {
                if (!entry.isIntersecting) continue;
                entry.target.classList.add("is-visible");
                observer.unobserve(entry.target);
            }
        }, { rootMargin: "0px 0px -6% 0px", threshold: 0.12 })
        : null;

    // On narrow windows the portal menu starts closed; it opens again when the window widens.
    const narrow = matchMedia("(max-width: 900px)");
    narrow.addEventListener("change", () =>
        document.querySelectorAll(".portal-menu").forEach(menu => menu.open = !narrow.matches));

    let pending = false;
    function scan() {
        pending = false;
        document.querySelectorAll(".portal-menu:not([data-menu-ready])").forEach(menu => {
            menu.setAttribute("data-menu-ready", "");
            if (narrow.matches) menu.open = false;
        });

        // Section tabs scroll sideways on narrow screens; bring the current one into view.
        document.querySelectorAll(".role-tabs:not([data-centered])").forEach(tabs => {
            tabs.setAttribute("data-centered", "");
            const active = tabs.querySelector(".active");
            if (active && tabs.scrollWidth > tabs.clientWidth) {
                tabs.scrollLeft = active.offsetLeft - (tabs.clientWidth - active.offsetWidth) / 2;
            }
        });

        // Home pickers on plain forms (student signup) load the map module on demand.
        document.querySelectorAll("[data-home-picker]:not([data-picker-ready])").forEach(element => {
            element.setAttribute("data-picker-ready", "");
            import(element.dataset.module)
                .then(module => module.picker(element, element.dataset.leaflet))
                .catch(() => {
                    const status = element.closest("[data-home-field]")?.querySelector("[data-home-status]");
                    if (status) status.textContent = "The map could not load. Check your connection and reload the page.";
                });
        });

        if (!observer || reducedMotion.matches) {
            root.classList.remove("js-reveal");
            return;
        }

        root.classList.add("js-reveal");
        document.querySelectorAll("[data-reveal]:not(.is-visible):not([data-observed])").forEach(element => {
            element.setAttribute("data-observed", "");
            observer.observe(element);
        });
    }

    function queueScan() {
        if (pending) return;
        pending = true;
        requestAnimationFrame(scan);
    }

    scan();
    document.addEventListener("DOMContentLoaded", queueScan);
    new MutationObserver(queueScan).observe(root, { childList: true, subtree: true });

    // Dropdowns built from <details data-dismissable> close on an outside click or Escape.
    document.addEventListener("click", event => {
        document.querySelectorAll("details[data-dismissable][open]").forEach(menu => {
            if (!menu.contains(event.target)) menu.open = false;
        });
    });

    document.addEventListener("keydown", event => {
        if (event.key !== "Escape") return;
        document.querySelectorAll("details[data-dismissable][open]").forEach(menu => {
            menu.open = false;
            menu.querySelector("summary")?.focus();
        });
    });

    // Forms with data-confirm="dialog-id" ask in that <dialog> before they submit.
    document.addEventListener("submit", event => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.dataset.confirm) return;
        if (form.dataset.confirmed === "true") {
            delete form.dataset.confirmed;
            return;
        }

        const dialog = document.getElementById(form.dataset.confirm);
        if (!(dialog instanceof HTMLDialogElement) || typeof dialog.showModal !== "function") return;
        event.preventDefault();
        document.querySelectorAll("details[data-dismissable][open]").forEach(menu => menu.open = false);
        dialog.returnValue = "";
        dialog.onclose = () => {
            if (dialog.returnValue !== "accept") return;
            form.dataset.confirmed = "true";
            form.requestSubmit();
        };
        dialog.showModal();
        dialog.querySelector("[data-dialog-cancel]")?.focus();
    }, true);

    document.addEventListener("click", event => {
        const action = event.target.closest("[data-dialog-accept], [data-dialog-cancel]");
        if (action) {
            action.closest("dialog")?.close(action.hasAttribute("data-dialog-accept") ? "accept" : "cancel");
            return;
        }

        // A click on the backdrop of an open dialog dismisses it.
        if (event.target instanceof HTMLDialogElement && event.target.open) {
            const box = event.target.getBoundingClientRect();
            const outside = event.clientX < box.left || event.clientX > box.right || event.clientY < box.top || event.clientY > box.bottom;
            if (outside) event.target.close("cancel");
        }
    });

    // Password fields: the eye button shows or hides the characters.
    document.addEventListener("click", event => {
        const button = event.target.closest("[data-password-toggle]");
        if (!button) return;
        const input = document.getElementById(button.getAttribute("aria-controls"));
        if (!input) return;
        const show = input.type === "password";
        input.type = show ? "text" : "password";
        button.setAttribute("aria-pressed", String(show));
        button.setAttribute("aria-label", show ? "Hide password" : "Show password");
        input.focus({ preventScroll: true });
    });

    // Hide revealed passwords again before submitting, so password managers treat them correctly.
    document.addEventListener("submit", event => {
        event.target.querySelectorAll?.("input[data-password-input]").forEach(input => input.type = "password");
        event.target.querySelectorAll?.("[data-password-toggle]").forEach(button => {
            button.setAttribute("aria-pressed", "false");
            button.setAttribute("aria-label", "Show password");
        });
    });

    // Keep unread counts current while a portal page stays open. Polls only while the tab is visible.
    const refreshNotifications = async () => {
        const counters = document.querySelectorAll("[data-notification-count]");
        if (counters.length === 0 || document.hidden) return;
        try {
            const response = await fetch("/account/notifications/summary", { headers: { Accept: "application/json" }, credentials: "same-origin" });
            if (!response.ok) return;
            const { unread, reviews } = await response.json();
            const label = unread > 99 ? "99+" : String(unread);
            document.querySelectorAll("[data-review-count]").forEach((badge) => {
                const count = reviews?.[badge.dataset.reviewCount] ?? 0;
                badge.textContent = count > 99 ? "99+" : String(count);
                badge.title = `${count} waiting for review`;
                badge.hidden = count === 0;
            });
            counters.forEach((counter) => {
                const changed = counter.textContent !== label;
                counter.textContent = label;
                counter.hidden = unread === 0;
                if (changed && unread > 0) {
                    counter.style.animation = "none";
                    void counter.offsetWidth;
                    counter.style.animation = "";
                }
            });
            const trigger = document.querySelector(".notification-trigger");
            trigger?.setAttribute("aria-label", unread === 0 ? "Notifications" : `Notifications, ${unread} unread`);
        } catch {
            // Offline or signed out: keep the last known count.
        }
    };
    setInterval(refreshNotifications, 45000);
    // Review pages call this after a decision so the counts beside the menu change at once.
    window.transitxRefreshCounts = refreshNotifications;
    document.addEventListener("visibilitychange", refreshNotifications);

    // The public header gains a shadow once the page scrolls.
    const markScroll = () => root.classList.toggle("is-scrolled", scrollY > 8);
    addEventListener("scroll", markScroll, { passive: true });
    markScroll();
})();
