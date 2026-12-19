(() => {
    const key = "drivehub.compare";
    const selected = () => {
        try {
            const value = JSON.parse(localStorage.getItem(key) || "[]");
            return Array.isArray(value) ? value.filter(id => typeof id === "string").slice(0, 3) : [];
        } catch { return []; }
    };
    const comparePage = location.pathname.toLowerCase().replace(/\/$/, "") === "/compare" ||
        location.pathname.toLowerCase().replace(/\/$/, "") === "/compare/index";
    const queryFor = ids => {
        const query = new URLSearchParams();
        ids.forEach(id => query.append("ids", id));
        return query.toString();
    };
    const refresh = () => {
        const ids = selected();
        document.querySelectorAll(".compare-toggle").forEach(button => {
            const active = ids.includes(button.dataset.compareId);
            button.textContent = active ? "Remove from compare" : "Add to compare";
            button.setAttribute("aria-pressed", String(active));
        });
    };

    if (comparePage && !location.search && selected().length) {
        location.replace(`${location.pathname}?${queryFor(selected())}`);
        return;
    }
    if (comparePage && new URLSearchParams(location.search).has("ids")) {
        const displayed = [...document.querySelectorAll(".compare-toggle")]
            .map(button => button.dataset.compareId).filter(Boolean).slice(0, 3);
        localStorage.setItem(key, JSON.stringify(displayed));
    }
    document.addEventListener("click", event => {
        const button = event.target.closest(".compare-toggle");
        if (!button) return;
        const id = button.dataset.compareId;
        let ids = selected();
        if (ids.includes(id)) ids = ids.filter(item => item !== id);
        else if (ids.length < 3) ids.push(id);
        else { alert("You can compare up to three parts."); return; }
        localStorage.setItem(key, JSON.stringify(ids));
        if (comparePage) location.href = `${location.pathname}${ids.length ? `?${queryFor(ids)}` : ""}`;
        else refresh();
    });
    refresh();
})();
