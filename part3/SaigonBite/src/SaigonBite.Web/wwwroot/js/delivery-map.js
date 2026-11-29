(() => {
    const element = document.querySelector('[data-delivery-map]');
    const dashboard = document.querySelector('[data-hub-map]');
    if (!window.L) return;
    const addTiles = map => L.tileLayer('https://tile.openstreetmap.org/{z}/{x}/{y}.png', {
        maxZoom: 19,
        attribution: '&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'
    }).addTo(map);
    if (dashboard) {
        const hubs = [...dashboard.querySelectorAll('[data-map-hub]')];
        if (!hubs.length) return;
        const first = hubs[0].dataset;
        const map = L.map(dashboard, { scrollWheelZoom: false }).setView([Number(first.lat), Number(first.lng)], 12);
        addTiles(map);
        const colors = { quiet: '#047857', normal: '#b45309', busy: '#dc2626' };
        const zones = hubs.map(hub => {
            const point = [Number(hub.dataset.lat), Number(hub.dataset.lng)];
            const color = colors[hub.dataset.level];
            const label = document.createElement('span');
            label.textContent = hub.dataset.hub + ' · ' + hub.dataset.load;
            L.circleMarker(point, { radius: 7, color, fillOpacity: 1 }).bindTooltip(label).addTo(map);
            return L.circle(point, { radius: 8000, color, fillOpacity: .045, weight: 1 }).addTo(map);
        });
        map.fitBounds(L.featureGroup(zones).getBounds(), { padding: [15, 15] });
    }
    if (!element) return;
    const lat = document.getElementById('Latitude');
    const lng = document.getElementById('Longitude');
    const hubPicker = element.hasAttribute('data-pick-hub');
    const coverageLimit = Number(element.dataset.maxDistance);
    const hasSavedPoint = element.dataset.lat && element.dataset.lng;
    const hub = hasSavedPoint ? [Number(element.dataset.lat), Number(element.dataset.lng)] : [10.7742, 106.7036];
    const map = L.map(element, { scrollWheelZoom: false }).setView(hub, 13);
    addTiles(map);
    if (!hubPicker) {
        const name = document.createElement('span');
        name.textContent = element.dataset.hub;
        L.circleMarker(hub, { color: '#047857', fillColor: '#059669', fillOpacity: 1, radius: 7 }).bindTooltip(name).addTo(map);
    }
    let delivery;
    const pointStyle = { color: '#9a3412', fillColor: '#c2410c', fillOpacity: 1, radius: 8 };
    if (!lat || !lng) {
        if (element.dataset.destinationLat && element.dataset.destinationLng) {
            const destination = [Number(element.dataset.destinationLat), Number(element.dataset.destinationLng)];
            L.circleMarker(destination, pointStyle).addTo(map);
            map.fitBounds([hub, destination], { padding: [30, 30], maxZoom: 16 });
        }
        return;
    }
    const distanceLabel = element.parentElement.querySelector('[data-pin-distance]');
    const outside = element.parentElement.querySelector('[data-pin-outside]');
    const formatter = new Intl.NumberFormat(element.dataset.language === 'vi' ? 'vi-VN' : 'en-US', {
        minimumFractionDigits: 2, maximumFractionDigits: 2
    });
    const toRadians = value => value * Math.PI / 180;
    function distanceTo(point) {
        const deltaLat = Math.sin(toRadians(point[0] - hub[0]) / 2);
        const deltaLng = Math.sin(toRadians(point[1] - hub[1]) / 2);
        const chord = deltaLat ** 2 + Math.cos(toRadians(hub[0])) * Math.cos(toRadians(point[0])) * deltaLng ** 2;
        return Math.round(2 * 6371.0088 * Math.asin(Math.sqrt(Math.min(1, chord))) * 100) / 100;
    }
    function setPin(point) {
        lat.value = point.lat.toFixed(6);
        lng.value = point.lng.toFixed(6);
        readPin();
    }
    function readPin() {
        const point = [Number(lat.value), Number(lng.value)];
        if (!lat.value || !lng.value || !lat.validity.valid || !lng.validity.valid) {
            if (delivery) {
                map.removeLayer(delivery);
                delivery = null;
            }
            if (distanceLabel) distanceLabel.hidden = outside.hidden = true;
            return;
        }
        if (delivery) delivery.setLatLng(point);
        else {
            delivery = L.marker(point, {
                draggable: true,
                icon: L.divIcon({ className: 'sb-location-pin', iconSize: [20, 20] })
            }).addTo(map);
            delivery.on('dragend', () => setPin(delivery.getLatLng()));
        }
        if (distanceLabel) {
            const distance = distanceTo(point);
            distanceLabel.querySelector('strong').textContent = formatter.format(distance);
            distanceLabel.hidden = false;
            outside.hidden = distance <= coverageLimit;
        }
        return point;
    }
    map.on('click', event => setPin(event.latlng));
    lat.addEventListener('input', readPin);
    lng.addEventListener('input', readPin);
    for (const coordinate of [lat, lng]) {
        coordinate.addEventListener('invalid', () => {
            const manual = coordinate.closest('[data-manual-pin]');
            if (manual) manual.open = true;
        });
    }
    const initial = readPin();
    if (initial && hubPicker) map.setView(initial, 15);
    else if (initial) map.fitBounds([hub, initial], { padding: [30, 30], maxZoom: 16 });
})();
