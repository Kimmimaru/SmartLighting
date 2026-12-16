// Leaflet renders real tiles only for the visible viewport. Marker layers are independent.
window.streets = {
    number(value) {
        if (typeof value === "number") return Number.isFinite(value) ? value : null;
        if (typeof value !== "string" || !/^[+-]?\d+(?:[.,]\d+)?$/.test(value.trim())) return null;
        const n = Number(value.replace(",", "."));
        return Number.isFinite(n) ? n : null;
    },
    point(item) {
        const lat = this.number(item.lat), lon = this.number(item.lon);
        return item.assignmentId && lat !== null && lon !== null && Math.abs(lat) <= 85.05112878 &&
            Math.abs(lon) <= 180 ? [lat,lon] : null;
    },
    plausible([lat,lon]) { return lat >= 50.15 && lat <= 50.75 && lon >= 30 && lon <= 31.1; },
    attach(map, alert, changed = () => {}) {
        let layer, failed = 0, loaded = 0, timer;
        function toggle(enabled, fault = false) {
            clearTimeout(timer);
            if (layer) { layer.off("tileerror tileload loading load"); layer.remove(); layer = null; }
            alert.hidden = !fault;
            changed(enabled);
            if (!enabled) return;
            layer = L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
                maxZoom: 19, attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'
            });
            layer.on("loading", () => {
                failed = loaded = 0;
                clearTimeout(timer);
                timer = setTimeout(() => { if (loaded === 0) toggle(false, true); }, 11000);
            });
            layer.on("tileerror", () => failed++);
            layer.on("tileload", () => loaded++);
            layer.on("load", () => {
                clearTimeout(timer);
                // Leaflet still reads layer._map while finishing the load notification.
                if (failed >= 3 && failed > loaded * 2) {
                    const current = layer;
                    queueMicrotask(() => { if (layer === current) toggle(false, true); });
                }
            });
            layer.addTo(map);
        }
        alert.querySelector("button").onclick = () => toggle(true);
        toggle(true);
        return toggle;
    }
};
