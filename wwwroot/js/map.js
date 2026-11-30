const map = L.map("map", { scrollWheelZoom: false }).setView([45.5017, -73.5673], 11);
L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", {
    maxZoom: 19,
    attribution: "&copy; OpenStreetMap contributors"
}).addTo(map);


map.on("click", () => map.scrollWheelZoom.enable());
map.on("mouseout", () => map.scrollWheelZoom.disable());

const input = document.getElementById("address");
const error = document.getElementById("error");
const button = document.getElementById("searchBtn");
let area = null; 

async function search() {
    error.textContent = "";
    const query = input.value.trim();

    if (!query) {
        error.textContent = "Please enter an address";
        input.focus();
        return;
    }

    try {
        const url = "https://nominatim.openstreetmap.org/search?format=json&limit=1&countrycodes=ca&q="
            + encodeURIComponent(query);
        const res = await fetch(url);
        if (!res.ok) throw new Error("Search failed: " + res.status);

        const data = await res.json();
        if (!data.length) {
            error.textContent = "Address not found. Try a street address or city.";
            return;
        }

        
        const lat = Math.round(parseFloat(data[0].lat) * 100) / 100;
        const lng = Math.round(parseFloat(data[0].lon) * 100) / 100;

        if (area) map.removeLayer(area); 
        area = L.circle([lat, lng], {
            radius: 800,
            color: "#087f73",
            fillOpacity: 0.2
        }).addTo(map).bindPopup("Approximate location").openPopup();

        map.setView([lat, lng], 14);
    } catch (err) {
        error.textContent = "Error searching for address";
        console.error(err);
    }
}

button.addEventListener("click", search);
input.addEventListener("keydown", (e) => {
    if (e.key === "Enter") {
        e.preventDefault();
        search();
    }
});