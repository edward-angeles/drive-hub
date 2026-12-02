(() => {
    const searchInput = document.getElementById("addressSearch");
    const searchButton = document.getElementById("findAddressButton");
    const status = document.getElementById("addressLookupStatus");

    if (!searchInput || !searchButton || !status) {
        return;
    }

    const fields = {
        street: document.querySelector('[name="ShippingStreet"]'),
        city: document.querySelector('[name="ShippingCity"]'),
        province: document.querySelector('[name="ShippingProvince"]'),
        postalCode: document.querySelector('[name="ShippingPostalCode"]'),
        country: document.querySelector('[name="ShippingCountry"]')
    };

    async function findAddress() {
        const query = searchInput.value.trim();

        if (!query) {
            status.textContent = "Enter a street address, city, or postal code to search.";
            searchInput.focus();
            return;
        }

        searchButton.disabled = true;
        status.textContent = "Searching Canadian addresses...";

        try {
            const params = new URLSearchParams({
                format: "jsonv2",
                addressdetails: "1",
                limit: "1",
                countrycodes: "ca",
                q: query
            });
            const response = await fetch(
                `https://nominatim.openstreetmap.org/search?${params.toString()}`,
                { headers: { Accept: "application/json" } }
            );

            if (!response.ok) {
                throw new Error(`Address lookup failed: ${response.status}`);
            }

            const results = await response.json();

            if (!Array.isArray(results)) {
                throw new Error("Address lookup returned an invalid response.");
            }

            if (results.length === 0 || !results[0].address) {
                status.textContent = "No matching Canadian address found. You can enter the address manually.";
                return;
            }

            const result = results[0];
            const address = result.address;
            const road = address.road ||
                address.pedestrian ||
                address.footway ||
                address.residential ||
                address.path ||
                "";
            const street = [address.house_number, road].filter(Boolean).join(" ");
            const city = address.city ||
                address.town ||
                address.village ||
                address.municipality ||
                address.suburb ||
                "";
            const province = address.state || address.province || address.region || "";
            const postalCode = address.postcode || "";
            const country = address.country || "Canada";

            if (fields.street) fields.street.value = street;
            if (fields.city) fields.city.value = city;
            if (fields.province) fields.province.value = province;
            if (fields.postalCode) fields.postalCode.value = postalCode;
            if (fields.country) fields.country.value = country;

            status.textContent = `Best match found: ${result.display_name || "address"}. Review the fields and complete any missing details.`;
        } catch (error) {
            console.error("Drive Hub: Could not look up checkout address", error);
            status.textContent = "Address lookup is unavailable right now. You can enter the address manually.";
        } finally {
            searchButton.disabled = false;
        }
    }

    searchButton.addEventListener("click", findAddress);
    searchInput.addEventListener("keydown", event => {
        if (event.key === "Enter") {
            event.preventDefault();
            findAddress();
        }
    });
})();
