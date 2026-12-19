const mapElement = document.getElementById("map");
const map = L.map(mapElement, { scrollWheelZoom: false }).setView([45.5017, -73.5673], 5);
L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
    maxZoom: 19,
    attribution: "&copy; OpenStreetMap contributors"
}).addTo(map);
map.on("click", () => map.scrollWheelZoom.enable());
map.on("mouseout", () => map.scrollWheelZoom.disable());

const input = document.getElementById("address");
const error = document.getElementById("error");
const button = document.getElementById("searchBtn");
let lookupArea = null;
let userSearched = false;

async function locate(query) {
    const url = "https://nominatim.openstreetmap.org/search?format=json&limit=1&countrycodes=ca&q=" + encodeURIComponent(query);
    const response = await fetch(url);
    if (!response.ok) throw new Error("Address lookup failed");
    const data = await response.json();
    if (!Array.isArray(data) || !data.length) return null;
    const lat = Number(data[0].lat);
    const lng = Number(data[0].lon);
    if (!Number.isFinite(lat) || !Number.isFinite(lng)) return null;
    return [Math.round(lat * 100) / 100, Math.round(lng * 100) / 100];
}

async function search() {
    error.textContent = "";
    const query = input.value.trim();
    if (!query) {
        error.textContent = "Please enter an address.";
        input.focus();
        return;
    }
    userSearched = true;
    button.disabled = true;
    try {
        const point = await locate(query);
        if (!point) {
            error.textContent = "Address not found. Try a street address or city.";
            return;
        }
        if (lookupArea) map.removeLayer(lookupArea);
        lookupArea = L.circle(point, { radius: 800, color: "#087f73", fillOpacity: 0.2 })
            .addTo(map).bindPopup("Searched area (approximate)").openPopup();
        map.setView(point, 12);
    } catch (err) {
        error.textContent = "Address lookup is unavailable. Please try again.";
        console.error(err);
    } finally {
        button.disabled = false;
    }
}

const listingLocation = mapElement.dataset.listingLocation?.trim();
if (listingLocation) {
    locate(listingLocation).then(point => {
        if (!point) {
            if (!userSearched) error.textContent = "The seller's area could not be located on the map.";
            return;
        }
        L.circle(point, { radius: 1200, color: "#3155a4", fillOpacity: 0.2 })
            .addTo(map).bindPopup("Seller-provided area (approximate)");
        if (!userSearched) map.setView(point, 11);
    }).catch(() => {
        if (!userSearched) error.textContent = "The seller's area could not be located on the map.";
    });
}
button.addEventListener("click", search);
input.addEventListener("keydown", event => {
    if (event.key === "Enter") {
        event.preventDefault();
        search();
    }
});
