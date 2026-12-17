// Personal dashboard: punch in/out, today's timeline, month calendar.
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    const root = $('me-page');
    if (!root) { return; }
    const { api, toast, icons, escapeHtml, time, minutesToHm, statusPill } = window.IIPL;

    let today = null;
    let busy = false;
    let pendingAfterConsent = null;
    const consentModal = new bootstrap.Modal($('consent-modal'));
    const nowIst = () => new Date();
    let calYear, calMonth;

    function tickClock() {
        $('me-clock').textContent = IIPL.timeSec(nowIst());
        $('me-date').textContent = IIPL.longDate(nowIst());
        if (today) { renderWorked(); }
    }

    function renderWorked() {
        // Total of every punch-in to punch-out pair today, plus the session that is open now.
        let mins = today.totalInOutMinutes || 0;
        if (today.isCheckedIn && today.openSessionStartUtc) {
            mins += (Date.now() - IIPL.parseUtc(today.openSessionStartUtc).getTime()) / 60000;
        }
        $('m-worked').textContent = minutesToHm(mins);
    }

    function fmtShift(t) {
        // "10:00:00" -> "10:00 AM"
        const [h, m] = t.split(':').map(Number);
        const ap = h >= 12 ? 'PM' : 'AM';
        return ((h % 12) || 12) + ':' + String(m).padStart(2, '0') + ' ' + ap;
    }

    function geoText(status) {
        return { Inside: 'inside the geofence', Outside: 'outside the geofence', Unknown: 'location not verified', NotApplicable: 'no geofence check' }[status] || status;
    }

    function renderToday() {
        const t = today;
        const btn = $('punch-btn');
        btn.disabled = false;
        btn.classList.toggle('out', t.isCheckedIn);
        $('punch-label').textContent = t.isCheckedIn ? 'Punch out' : 'Punch in';
        btn.querySelector('[data-lucide], svg').outerHTML = '<i data-lucide="' + (t.isCheckedIn ? 'log-out' : 'fingerprint') + '"></i>';
        $('punch-hint').textContent = t.isCheckedIn
            ? 'Checked in since ' + time(t.openSessionStartUtc)
            : (t.firstCheckInUtc ? 'You can punch in again to start a new session.' : 'Shift starts at ' + fmtShift(t.shiftStart));
        const sessions = t.events.filter(e => e.eventType === 'CheckIn').length;
        $('m-sessions').textContent = sessions > 1 ? sessions + ' sessions' : '';

        const badges = [];
        if (t.status) { badges.push(statusPill(t.status)); }
        else if (t.isWeeklyOff) { badges.push(statusPill('WeeklyOff')); }
        else { badges.push(statusPill('NotCheckedIn')); }
        if (t.lateMinutes > 0) { badges.push('<span class="pill pill-warning no-dot">' + t.lateMinutes + ' min late</span>'); }
        $('me-badges').innerHTML = badges.join('');

        $('m-in').textContent = time(t.firstCheckInUtc);
        $('m-out').textContent = t.isCheckedIn ? '—' : time(t.lastCheckOutUtc);
        $('m-shift').textContent = fmtShift(t.shiftStart) + ' – ' + fmtShift(t.shiftEnd);
        renderWorked();

        const tl = $('me-timeline');
        if (!t.events.length) {
            tl.innerHTML = '<li class="faint">No punches yet today.</li>';
        } else {
            tl.innerHTML = t.events.map(e => {
                const out = e.eventType === 'CheckOut';
                const dist = e.distanceMeters != null ? ' · ' + Math.round(e.distanceMeters) + ' m from office' : '';
                const flag = e.riskFlags && e.riskFlags !== 'None' ? ' <span class="pill pill-danger no-dot">Flagged</span>' : '';
                return '<li><span class="dot ' + (out ? 'out' : '') + '"></span><strong>' + (out ? 'Punched out' : 'Punched in') + '</strong> at ' + time(e.occurredAtUtc) +
                    flag + '<div class="faint small">' + escapeHtml(e.method === 'Field' ? 'Field visit' : 'Office') + ' · ' + escapeHtml(geoText(e.geofenceStatus)) + dist + (e.verificationStatus === 'LowAccuracy' ? ' · low GPS accuracy' : '') + '</div></li>';
            }).join('');
        }

        $('me-office').innerHTML = t.office
            ? '<div class="geo-status"><i data-lucide="building-2"></i><span>Your office: <strong>' + escapeHtml(t.office.name) + '</strong> · allowed radius ' + t.office.radiusMeters + ' m, max GPS error ' + t.office.maxAccuracyMeters + ' m</span></div>'
            : '<div class="geo-status"><i data-lucide="triangle-alert"></i><span>No office location is assigned to you. Contact HR if you work from an office.</span></div>';
        icons();
    }

    async function loadToday() {
        const r = await api('/web-api/attendance/today');
        if (!r.ok) {
            $('punch-label').textContent = 'Unavailable';
            $('punch-hint').textContent = r.error || '';
            return;
        }
        today = r.data;
        renderToday();
    }

    function setGeo(icon, html) {
        $('me-geo').innerHTML = '<i data-lucide="' + icon + '"></i><span>' + html + '</span>';
        icons();
    }

    async function punch() {
        if (busy || !today) { return; }
        if (today.consentRequired) {
            pendingAfterConsent = punch;
            consentModal.show();
            return;
        }
        busy = true;
        const btn = $('punch-btn');
        const label = $('punch-label');
        const checkingOut = today.isCheckedIn;
        btn.disabled = true;
        label.textContent = 'Locating…';
        setGeo('locate', '<span class="spinner-inline"></span> Reading your location once…');

        const pos = await IIPL.getPosition();
        if (pos.error) {
            setGeo('map-pin-off', escapeHtml(pos.error));
        } else {
            setGeo('map-pin', 'Location read with ±' + Math.round(pos.accuracy) + ' m accuracy.');
        }
        label.textContent = checkingOut ? 'Punching out…' : 'Punching in…';

        const body = {
            latitude: pos.error ? null : pos.latitude,
            longitude: pos.error ? null : pos.longitude,
            accuracyMeters: pos.error ? null : pos.accuracy,
            clientTimeUtc: new Date().toISOString(),
            deviceRef: IIPL.deviceRef(),
            idempotencyKey: IIPL.newIdempotencyKey()
        };
        const r = await api('/web-api/attendance/' + (checkingOut ? 'check-out' : 'check-in'), { method: 'POST', body });
        busy = false;
        if (r.ok) {
            toast(r.data.message, 'success');
            await loadToday();
            loadMonth();
        } else {
            toast(r.error, 'error');
            setGeo('circle-alert', escapeHtml(r.error));
            renderToday();
        }
    }

    $('consent-accept').addEventListener('click', async () => {
        const r = await api('/web-api/attendance/consent', { method: 'POST' });
        if (!r.ok) { toast(r.error, 'error'); return; }
        today.consentRequired = false;
        consentModal.hide();
        if (pendingAfterConsent) { const fn = pendingAfterConsent; pendingAfterConsent = null; fn(); }
    });

    $('punch-btn').addEventListener('click', punch);

    // ---- Month calendar ----
    async function loadMonth() {
        const r = await api('/web-api/attendance/month?year=' + calYear + '&month=' + calMonth);
        if (!r.ok) { return; }
        const m = r.data;
        const title = new Date(calYear, calMonth - 1, 1).toLocaleDateString('en-IN', { month: 'long', year: 'numeric' });
        $('cal-title').textContent = title;
        const first = new Date(calYear, calMonth - 1, 1).getDay();
        const todayStr = new Date().toLocaleDateString('en-CA', { timeZone: 'Asia/Kolkata' });
        let html = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'].map(d => '<div class="cal-head">' + d + '</div>').join('');
        for (let i = 0; i < first; i++) { html += '<div class="cal-day empty"></div>'; }
        m.days.forEach(d => {
            const st = d.status || (d.isWeeklyOff ? 'WeeklyOff' : null);
            const cls = ['cal-day', d.isFuture ? 'future' : '', d.date === todayStr ? 'today' : ''].join(' ');
            const tip = (st ? st : 'No record') + (d.workedMinutes ? ' · ' + minutesToHm(d.workedMinutes) : '');
            html += '<div class="' + cls + '" title="' + escapeHtml(tip) + '"><span class="n">' + Number(d.date.slice(8)) + '</span>' +
                (st ? '<span class="s st-' + st + '"></span>' : '') + '</div>';
        });
        $('cal-grid').innerHTML = html;
        $('k-present').textContent = m.present + m.late + m.fieldDuty;
        $('k-late').textContent = m.late;
        $('k-absent').textContent = m.absent;
        $('k-hours').textContent = Math.round(m.totalWorkedMinutes / 6) / 10;
    }

    function shiftMonth(delta) {
        calMonth += delta;
        if (calMonth < 1) { calMonth = 12; calYear--; }
        if (calMonth > 12) { calMonth = 1; calYear++; }
        loadMonth();
    }
    $('cal-prev').addEventListener('click', () => shiftMonth(-1));
    $('cal-next').addEventListener('click', () => shiftMonth(1));

    // ---- Field summary ----
    async function loadField() {
        const el = $('me-field');
        if (!el) { return; }
        const r = await api('/web-api/field/mine');
        if (!r.ok) { el.textContent = r.error; return; }
        const items = r.data.filter(a => ['Assigned', 'Accepted', 'InProgress'].includes(a.status));
        if (!items.length) { el.innerHTML = '<span class="faint">No upcoming field assignments.</span>'; return; }
        el.innerHTML = '<div class="row g-3">' + items.slice(0, 3).map(a =>
            '<div class="col-md-4"><div class="assignment h-100"><div class="d-flex justify-content-between gap-2 mb-1"><h4>' + escapeHtml(a.destinationName) + '</h4>' +
            '<span class="pill pill-info">' + escapeHtml(a.status) + '</span></div><div class="faint small">' + IIPL.shortDate(a.expectedDate) +
            (a.expectedStartTime ? ' · ' + fmtShift(a.expectedStartTime) : '') + '</div><div class="muted small mt-2">' + escapeHtml(a.purpose) + '</div></div></div>').join('') + '</div>';
    }

    // Live: refresh when this employee's attendance changes elsewhere (another tab or device).
    if (IIPL.realtime) { IIPL.realtime.on(() => loadToday()); }

    const parts = new Date().toLocaleDateString('en-CA', { timeZone: 'Asia/Kolkata' }).split('-');
    calYear = Number(parts[0]);
    calMonth = Number(parts[1]);
    tickClock();
    setInterval(tickClock, 1000);
    loadToday();
    loadMonth();
    if (root.dataset.field === '1') { loadField(); }
})();
