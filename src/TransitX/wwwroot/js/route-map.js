// Leaflet maps for routes, stops and a student's home pin. Loaded as a module by RouteMap.razor.
// The page passes plain data; the map reports clicks and drags back to .NET.

const tiles = "https://tile.openstreetmap.org/{z}/{x}/{y}.png";
const attribution = '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors';
const maps = new WeakMap();
const leafletIntegrity = "sha256-20nQCchB9co0qIjJZRGuk2/Z9VM+kNiyxNV1lvTlZBo=";
let leafletLoading;

// Leaflet loads on the first map, with its published integrity hash, so other pages never download it.
function ensureLeaflet(source) {
    if (window.L) return Promise.resolve();
    leafletLoading ??= new Promise((resolve, reject) => {
        const script = document.createElement("script");
        script.src = source;
        script.integrity = leafletIntegrity;
        script.crossOrigin = "anonymous";
        script.onload = () => resolve();
        script.onerror = () => { leafletLoading = undefined; reject(new Error("The map library could not load.")); };
        document.head.appendChild(script);
    });
    return leafletLoading;
}

function escapeHtml(text) {
    return String(text ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
}

function stopIcon(order, selected) {
    return L.divIcon({
        className: "map-pin-wrap",
        html: `<span class="map-pin map-pin-stop${selected ? " is-selected" : ""}">${order}</span>`,
        iconSize: [34, 34],
        iconAnchor: [17, 17],
        popupAnchor: [0, -16]
    });
}

const campusIcon = () => L.divIcon({
    className: "map-pin-wrap",
    html: '<span class="map-pin map-pin-campus"><svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="M22 10 12 5 2 10l10 5 10-5Z"/><path d="M6 12v5c3 2 9 2 12 0v-5"/></svg></span>',
    iconSize: [40, 40],
    iconAnchor: [20, 20],
    popupAnchor: [0, -18]
});

const homeIcon = () => L.divIcon({
    className: "map-pin-wrap",
    html: '<span class="map-pin map-pin-home"><svg viewBox="0 0 24 24" width="18" height="18" aria-hidden="true"><path d="m3 10 9-7 9 7v10a1 1 0 0 1-1 1h-5v-7H9v7H4a1 1 0 0 1-1-1Z"/></svg></span>',
    iconSize: [38, 38],
    iconAnchor: [19, 19],
    popupAnchor: [0, -18]
});

const pendingIcon = () => L.divIcon({
    className: "map-pin-wrap",
    html: '<span class="map-pin map-pin-pending"><span></span></span>',
    iconSize: [30, 30],
    iconAnchor: [15, 15]
});

function render(state, data) {
    const { map, layer, dotnet } = state;
    layer.clearLayers();
    const bounds = [];
    const campus = [data.campus.latitude, data.campus.longitude];
    bounds.push(campus);

    const path = typeof data.path === "string" ? JSON.parse(data.path) : data.path;
    if (path && path.length > 1) {
        const line = path.map(([lng, lat]) => [lat, lng]);
        L.polyline(line, { className: "map-route-casing", weight: 9, interactive: false }).addTo(layer);
        L.polyline(line, { className: "map-route-line", weight: 5, interactive: false }).addTo(layer);
        line.forEach((point) => bounds.push(point));
    } else if (data.stops.length > 0 || data.start) {
        const line = data.stops.filter((s) => s.latitude != null).map((s) => [s.latitude, s.longitude]);
        if (data.start) line.unshift([data.start.latitude, data.start.longitude]);
        line.push(campus);
        L.polyline(line, { className: "map-route-draft", weight: 4, dashArray: "8 10", interactive: false }).addTo(layer);
    }

    L.marker(campus, { icon: campusIcon(), keyboard: false, zIndexOffset: 500 })
        .bindPopup(`<strong>${escapeHtml(data.campus.name)}</strong><br>Final stop in the morning, first stop on the way back`)
        .addTo(layer);

    for (const stop of data.stops) {
        if (stop.latitude == null || stop.longitude == null) continue;
        const point = [stop.latitude, stop.longitude];
        bounds.push(point);
        const marker = L.marker(point, {
            icon: stopIcon(stop.order, stop.id === data.selectedStopId),
            draggable: data.mode === "edit",
            title: stop.name,
            alt: `Stop ${stop.order}: ${stop.name}`,
            riseOnHover: true
        });
        const times = stop.time ? `<br><span class="map-popup-time">${escapeHtml(stop.time)}</span>` : "";
        marker.bindPopup(`<strong>${stop.order}. ${escapeHtml(stop.name)}</strong>${times}`);
        if (data.mode === "edit") {
            marker.on("dragend", () => {
                const moved = marker.getLatLng();
                dotnet.invokeMethodAsync("StopDragged", stop.id, moved.lat, moved.lng);
            });
            marker.on("click", () => dotnet.invokeMethodAsync("StopSelected", stop.id));
        }
        marker.addTo(layer);
    }

    if (data.start) {
        const start = [data.start.latitude, data.start.longitude];
        bounds.push(start);
        L.marker(start, { icon: homeIcon(), zIndexOffset: 450, title: data.start.label, alt: data.start.label, keyboard: false })
            .bindPopup(`<strong>${escapeHtml(data.start.label)}</strong><br>${escapeHtml(data.start.note)}`)
            .addTo(layer);
    }

    if (data.home) {
        const home = [data.home.latitude, data.home.longitude];
        bounds.push(home);
        L.marker(home, { icon: homeIcon(), zIndexOffset: 400, title: "Your home" }).bindPopup("<strong>Your home</strong><br>Only you can see this pin").addTo(layer);
        if (data.assignedStop) {
            L.polyline([home, [data.assignedStop.latitude, data.assignedStop.longitude]],
                { className: "map-walk-line", weight: 3, dashArray: "2 8", interactive: false }).addTo(layer);
        }
    }

    if (data.pending) {
        L.marker([data.pending.latitude, data.pending.longitude], { icon: pendingIcon(), interactive: false, zIndexOffset: 800 }).addTo(layer);
    }

    if (!state.fitted || data.refit) {
        if (bounds.length > 1) map.fitBounds(bounds, { padding: [36, 36], maxZoom: 15 });
        else map.setView(campus, 13);
        state.fitted = true;
    }

    state.mode = data.mode;
    map.getContainer().classList.toggle("is-picking", data.mode === "edit" || data.mode === "pick-home");
}

export async function create(element, data, dotnet, leafletSource) {
    await ensureLeaflet(leafletSource);
    const map = L.map(element, { zoomControl: true, scrollWheelZoom: false, attributionControl: true });
    L.tileLayer(tiles, { maxZoom: 19, attribution }).addTo(map);
    const layer = L.layerGroup().addTo(map);
    const state = { map, layer, dotnet, fitted: false, mode: data.mode };
    map.on("click", (event) => {
        if (state.mode === "edit" || state.mode === "pick-home") {
            dotnet.invokeMethodAsync("MapClicked", event.latlng.lat, event.latlng.lng);
        }
    });
    // Scroll zoom only after the map is clicked, so the page still scrolls past it.
    map.on("focus click", () => map.scrollWheelZoom.enable());
    map.on("blur mouseout", () => map.scrollWheelZoom.disable());
    maps.set(element, state);
    render(state, data);
    requestAnimationFrame(() => map.invalidateSize());
}

/**
 * A home pin for a plain form such as signup, which has no circuit: a click, a drag or the device's location sets the pin,
 * and its position goes into the form inputs named by data-lat-input and data-lng-input. The server checks it again.
 */
export async function picker(element, leafletSource) {
    if (maps.has(element)) return;
    await ensureLeaflet(leafletSource);
    const form = element.closest("form") ?? document;
    const field = element.closest("[data-home-field]") ?? element.parentElement;
    const latInput = form.querySelector(`[name="${element.dataset.latInput}"]`);
    const lngInput = form.querySelector(`[name="${element.dataset.lngInput}"]`);
    const status = field.querySelector("[data-home-status]");
    const campusName = element.dataset.campusName;
    const campus = L.latLng(Number(element.dataset.campusLat), Number(element.dataset.campusLng));
    const radiusKm = Number(element.dataset.radiusKm);

    const map = L.map(element, { scrollWheelZoom: false });
    L.tileLayer(tiles, { maxZoom: 19, attribution }).addTo(map);
    L.marker(campus, { icon: campusIcon(), keyboard: false, zIndexOffset: 500 })
        .bindPopup(`<strong>${escapeHtml(campusName)}</strong>`).addTo(map);
    let marker = null;
    let last = null;

    const say = (text, error) => {
        status.textContent = text;
        status.classList.toggle("is-error", !!error);
    };
    const place = (lat, lng, zoom) => {
        const point = L.latLng(Math.round(lat * 1e6) / 1e6, Math.round(lng * 1e6) / 1e6);
        if (point.distanceTo(campus) > radiusKm * 1000) {
            if (marker && last) marker.setLatLng(last);
            say(`Choose a point within ${radiusKm} km of ${campusName}.`, true);
            return;
        }
        last = point;
        latInput.value = String(point.lat);
        lngInput.value = String(point.lng);
        if (!marker) {
            marker = L.marker(point, { icon: homeIcon(), draggable: true, title: "Your home", alt: "Your home", zIndexOffset: 400 }).addTo(map);
            marker.on("dragend", () => {
                const moved = marker.getLatLng();
                place(moved.lat, moved.lng, false);
            });
        } else {
            marker.setLatLng(point);
        }
        if (zoom) map.setView(point, Math.max(map.getZoom() || 0, 15));
        say("Home pinned. Drag the pin or click the map to move it.");
    };

    map.on("click", (event) => place(event.latlng.lat, event.latlng.lng, false));
    map.on("focus click", () => map.scrollWheelZoom.enable());
    map.on("blur mouseout", () => map.scrollWheelZoom.disable());
    field.querySelector("[data-home-locate]")?.addEventListener("click", async () => {
        say("Finding your location…");
        const found = await locate();
        if (found) place(found[0], found[1], true);
        else say("Your location is unavailable. Click the map where you live instead.", true);
    });

    if (latInput.value && lngInput.value) {
        map.setView(campus, 12);
        place(Number(latInput.value), Number(lngInput.value), true);
    } else {
        map.setView(campus, 12);
        say("Click the map where you live, or use your location.");
    }

    maps.set(element, { map });
    requestAnimationFrame(() => map.invalidateSize());
}

export function update(element, data) {
    const state = maps.get(element);
    if (state) render(state, data);
}

export function focus(element, latitude, longitude) {
    maps.get(element)?.map.flyTo([latitude, longitude], 16, { duration: 0.6 });
}

/** Asks the browser for the device's position; resolves to [latitude, longitude] or null. */
export function locate() {
    if (!("geolocation" in navigator)) return Promise.resolve(null);
    return new Promise((resolve) => navigator.geolocation.getCurrentPosition(
        (position) => resolve([position.coords.latitude, position.coords.longitude]),
        () => resolve(null),
        { enableHighAccuracy: true, timeout: 10000, maximumAge: 60000 }));
}

export function dispose(element) {
    const state = maps.get(element);
    if (!state) return;
    state.map.remove();
    maps.delete(element);
}

/**
 * Fetches a road route from OSRM in the browser, for when the server cannot reach it (Windows 10 servers cannot
 * negotiate the TLS 1.3 the public OSRM servers require). Returns a trimmed response with an encoded line and the leg
 * times, small enough for the circuit, or null. The server checks it before saving anything.
 */
export async function road(serviceUrl, points) {
    if (!Array.isArray(points) || points.length < 2) return null;
    const coordinates = points.map(([latitude, longitude]) => `${longitude.toFixed(6)},${latitude.toFixed(6)}`).join(";");
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), 10000);
    try {
        const response = await fetch(`${serviceUrl}/route/v1/driving/${coordinates}?overview=simplified&geometries=polyline`, {
            signal: controller.signal, credentials: "omit", referrerPolicy: "no-referrer"
        });
        if (!response.ok) return null;
        const data = await response.json();
        const route = data && data.code === "Ok" && Array.isArray(data.routes) ? data.routes[0] : null;
        if (!route || typeof route.geometry !== "string" || !Array.isArray(route.legs)) return null;
        const trimmed = JSON.stringify({
            code: "Ok",
            routes: [{ geometry: route.geometry, legs: route.legs.map(leg => ({ duration: leg.duration, distance: leg.distance })) }]
        });
        return trimmed.length <= 20000 ? trimmed : null;
    } catch {
        return null;
    } finally {
        clearTimeout(timer);
    }
}
