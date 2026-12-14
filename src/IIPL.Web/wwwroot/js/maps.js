// Leaflet helpers. Maps use OpenStreetMap tiles; no location is read from the browser here
// except when an administrator presses "Use my current location" on a picker.
(function () {
    'use strict';
    if (!window.L) { return; }
    const tiles = () => L.tileLayer('https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png', { maxZoom: 19, attribution: '&copy; OpenStreetMap contributors' });
    const color = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
    const dot = (fill) => ({ radius: 8, color: '#fff', weight: 2, fillColor: fill, fillOpacity: 1 });

    // 1) Read-only list of punch points: <div id="punch-map" data-points='[{lat,lng,type,at,geo}]'>
    const punchEl = document.getElementById('punch-map');
    if (punchEl) {
        const pts = JSON.parse(punchEl.dataset.points || '[]');
        const map = L.map(punchEl);
        tiles().addTo(map);
        map.setView(pts.length ? [pts[0].lat, pts[0].lng] : [20.59, 78.96], pts.length ? 15 : 5);
        const layer = L.featureGroup().addTo(map);
        pts.forEach(p => {
            L.circleMarker([p.lat, p.lng], dot(p.type === 'CheckOut' ? color('--danger') : color('--success')))
                .bindPopup('<strong>' + (p.type === 'CheckOut' ? 'Punch out' : 'Punch in') + '</strong><br>' + IIPL.escapeHtml(p.at) + ' IST<br>Geofence: ' + IIPL.escapeHtml(p.geo))
                .addTo(layer);
        });
        if (pts.length) { map.fitBounds(layer.getBounds().pad(0.3), { maxZoom: 16 }); } else { map.setView([20.59, 78.96], 5); }
    }

    // 2) Geofence picker: <div data-geo-picker data-lat-input="#Latitude" data-lng-input="#Longitude" data-radius-input="#RadiusMeters">
    document.querySelectorAll('[data-geo-picker]').forEach(el => {
        const latIn = document.querySelector(el.dataset.latInput);
        const lngIn = document.querySelector(el.dataset.lngInput);
        const radIn = el.dataset.radiusInput ? document.querySelector(el.dataset.radiusInput) : null;
        const map = L.map(el);
        tiles().addTo(map);
        let marker = null, circle = null;
        const lat = parseFloat(latIn.value), lng = parseFloat(lngIn.value);
        const has = !isNaN(lat) && !isNaN(lng) && !(lat === 0 && lng === 0);

        function place(latlng, pan) {
            const accent = color('--accent');
            if (!marker) {
                marker = L.marker(latlng, { draggable: true }).addTo(map);
                marker.on('dragend', () => place(marker.getLatLng(), false));
            } else { marker.setLatLng(latlng); }
            const r = radIn ? Math.max(1, parseInt(radIn.value || '0', 10)) : 0;
            if (r) {
                if (!circle) { circle = L.circle(latlng, { radius: r, color: accent, fillColor: accent, fillOpacity: 0.12, weight: 2 }).addTo(map); }
                else { circle.setLatLng(latlng); circle.setRadius(r); }
            }
            latIn.value = latlng.lat.toFixed(6);
            lngIn.value = latlng.lng.toFixed(6);
            if (pan) { map.setView(latlng, Math.max(map.getZoom() || 0, 16)); }
        }

        if (has) { map.setView([lat, lng], 16); place(L.latLng(lat, lng), false); } else { map.setView([22.5, 79], 5); }
        map.on('click', e => place(e.latlng, false));
        [latIn, lngIn].forEach(i => i.addEventListener('change', () => {
            const a = parseFloat(latIn.value), b = parseFloat(lngIn.value);
            if (!isNaN(a) && !isNaN(b)) { place(L.latLng(a, b), true); }
        }));
        if (radIn) { radIn.addEventListener('input', () => { if (marker) { place(marker.getLatLng(), false); } }); }

        const useMe = el.dataset.useMe ? document.querySelector(el.dataset.useMe) : null;
        if (useMe) {
            useMe.addEventListener('click', async () => {
                useMe.disabled = true;
                const pos = await IIPL.getPosition();
                useMe.disabled = false;
                if (pos.error) { IIPL.toast(pos.error, 'error'); return; }
                place(L.latLng(pos.latitude, pos.longitude), true);
                IIPL.toast('Placed at your current location (±' + Math.round(pos.accuracy) + ' m).', 'info');
            });
        }
    });

    // 3) Destination + visit view: <div id="visit-map" data-dest='{lat,lng,radius,name}' data-visit='{inLat,inLng,outLat,outLng}'>
    const visitEl = document.getElementById('visit-map');
    if (visitEl) {
        const dest = JSON.parse(visitEl.dataset.dest || 'null');
        const visit = JSON.parse(visitEl.dataset.visit || 'null');
        const map = L.map(visitEl);
        tiles().addTo(map);
        // A view must exist before circles are added (they need the map projection).
        const first = dest && dest.lat != null ? [dest.lat, dest.lng] : visit && visit.inLat != null ? [visit.inLat, visit.inLng] : [22.5, 79];
        map.setView(first, dest && dest.lat != null ? 15 : 5);
        const layer = L.featureGroup().addTo(map);
        if (dest && dest.lat != null) {
            L.circle([dest.lat, dest.lng], { radius: dest.radius, color: color('--accent'), fillOpacity: 0.1, weight: 2 }).addTo(layer);
            L.marker([dest.lat, dest.lng]).bindPopup('<strong>' + IIPL.escapeHtml(dest.name) + '</strong><br>Destination').addTo(layer);
        }
        if (visit && visit.inLat != null) { L.circleMarker([visit.inLat, visit.inLng], dot(color('--success'))).bindPopup('Check-in').addTo(layer); }
        if (visit && visit.outLat != null) { L.circleMarker([visit.outLat, visit.outLng], dot(color('--danger'))).bindPopup('Check-out').addTo(layer); }
        if (layer.getLayers().length > 1) { map.fitBounds(layer.getBounds().pad(0.4), { maxZoom: 16 }); }
    }
})();
