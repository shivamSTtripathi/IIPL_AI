// IIPL shared client helpers. No location is ever read here unless a page calls IIPL.getPosition()
// in response to the user pressing a button.
(function () {
    'use strict';

    const IST = 'Asia/Kolkata';
    const fmtTime = new Intl.DateTimeFormat('en-IN', { timeZone: IST, hour: '2-digit', minute: '2-digit', hour12: true });
    const fmtTimeSec = new Intl.DateTimeFormat('en-IN', { timeZone: IST, hour: '2-digit', minute: '2-digit', second: '2-digit', hour12: true });
    const fmtDate = new Intl.DateTimeFormat('en-IN', { timeZone: IST, weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
    const fmtShort = new Intl.DateTimeFormat('en-IN', { timeZone: IST, day: '2-digit', month: 'short' });

    function icons() { if (window.lucide) { window.lucide.createIcons(); } }

    function antiForgeryToken() {
        const el = document.querySelector('#af-token input[name="__RequestVerificationToken"]');
        return el ? el.value : '';
    }

    function escapeHtml(s) {
        return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    }

    /** JSON fetch with antiforgery header. Resolves { ok, status, data, error }. */
    async function api(url, options) {
        const opts = Object.assign({ method: 'GET', headers: {} }, options || {});
        opts.headers = Object.assign({ 'Accept': 'application/json' }, opts.headers);
        if (opts.body !== undefined && typeof opts.body !== 'string') {
            opts.body = JSON.stringify(opts.body);
            opts.headers['Content-Type'] = 'application/json';
        }
        if (opts.method !== 'GET') { opts.headers['RequestVerificationToken'] = antiForgeryToken(); }
        opts.credentials = 'same-origin';
        let res;
        try {
            res = await fetch(url, opts);
        } catch (e) {
            return { ok: false, status: 0, error: 'Network error. Check your connection and try again.' };
        }
        if (res.status === 401) { window.location.href = '/Account/Login?returnUrl=' + encodeURIComponent(location.pathname); return { ok: false, status: 401 }; }
        if (res.status === 429) { return { ok: false, status: 429, error: 'Too many attempts. Please wait a minute and try again.' }; }
        let data = null;
        const text = await res.text();
        if (text) { try { data = JSON.parse(text); } catch (e) { data = null; } }
        if (!res.ok) {
            let msg = (data && (data.title || data.detail)) || 'Request failed (' + res.status + ').';
            if (data && data.errors) {
                const all = Object.values(data.errors).flat();
                if (all.length) { msg = all.join(' '); }
            }
            return { ok: false, status: res.status, data, error: msg };
        }
        return { ok: true, status: res.status, data };
    }

    function toast(message, kind) {
        const stack = document.getElementById('toast-stack');
        if (!stack) { return; }
        const icon = kind === 'error' ? 'circle-alert' : kind === 'success' ? 'circle-check' : 'info';
        const el = document.createElement('div');
        el.className = 'app-toast ' + (kind || 'info');
        el.innerHTML = '<i data-lucide="' + icon + '"></i><div>' + escapeHtml(message) + '</div>';
        stack.appendChild(el);
        icons();
        setTimeout(() => { el.style.opacity = '0'; el.style.transition = 'opacity .3s'; setTimeout(() => el.remove(), 300); }, 5200);
    }

    /** Stable random per-browser reference so a device change can be flagged. It holds no personal data. */
    function deviceRef() {
        try {
            let ref = localStorage.getItem('iipl-device-ref');
            if (!ref) {
                ref = (crypto.randomUUID ? crypto.randomUUID() : String(Date.now()) + Math.random().toString(16).slice(2));
                localStorage.setItem('iipl-device-ref', ref);
            }
            return ref;
        } catch (e) { return null; }
    }

    function newIdempotencyKey() {
        return crypto.randomUUID ? crypto.randomUUID() : String(Date.now()) + Math.random().toString(16).slice(2);
    }

    /** One-shot foreground location read, only called from a user action. */
    function getPosition(timeoutMs) {
        return new Promise((resolve) => {
            if (!('geolocation' in navigator)) { resolve({ error: 'This browser does not support location.' }); return; }
            navigator.geolocation.getCurrentPosition(
                p => resolve({ latitude: +p.coords.latitude.toFixed(6), longitude: +p.coords.longitude.toFixed(6), accuracy: Math.round(p.coords.accuracy * 100) / 100 }),
                err => {
                    const map = { 1: 'Location permission was denied. Allow location for this site in your browser settings to punch in.', 2: 'Your location could not be determined. Move near a window or enable GPS and try again.', 3: 'Getting your location took too long. Please try again.' };
                    resolve({ error: map[err.code] || 'Location unavailable.' });
                },
                { enableHighAccuracy: true, timeout: timeoutMs || 15000, maximumAge: 0 });
        });
    }

    function minutesToHm(m) {
        m = Math.max(0, Math.round(m || 0));
        const h = Math.floor(m / 60), r = m % 60;
        return h + 'h ' + String(r).padStart(2, '0') + 'm';
    }

    const statusMeta = {
        Present: ['Present', 'pill-success'], Late: ['Late', 'pill-warning'], HalfDay: ['Half day', 'pill-warning'],
        Absent: ['Absent', 'pill-danger'], FieldDuty: ['Field duty', 'pill-info'], WorkFromHome: ['Work from home', 'pill-info'],
        Incomplete: ['Incomplete', 'pill-danger'], WeeklyOff: ['Weekly off', 'pill-muted'], Holiday: ['Holiday', 'pill-muted'], OnLeave: ['On leave', 'pill-muted'],
        NotCheckedIn: ['Not checked in', 'pill-muted'], CheckedIn: ['Checked in', 'pill-accent'], CheckedOut: ['Checked out', 'pill-muted'], InField: ['In field', 'pill-info']
    };
    function statusPill(status) {
        const m = statusMeta[status] || [status || '—', 'pill-muted'];
        return '<span class="pill ' + m[1] + '">' + escapeHtml(m[0]) + '</span>';
    }

    function parseUtc(v) { if (!v) { return null; } return new Date(/[zZ]|[+-]\d\d:\d\d$/.test(v) ? v : v + 'Z'); }

    const IIPL = {
        api, toast, icons, escapeHtml, deviceRef, newIdempotencyKey, getPosition, minutesToHm, statusPill, parseUtc,
        time: v => { const d = parseUtc(v); return d ? fmtTime.format(d) : '—'; },
        timeSec: d => fmtTimeSec.format(d),
        longDate: d => fmtDate.format(d),
        shortDate: v => fmtShort.format(typeof v === 'string' ? new Date(v + 'T00:00:00+05:30') : v),
        cssVar: name => getComputedStyle(document.documentElement).getPropertyValue(name).trim(),
        onThemeChange: []
    };
    window.IIPL = IIPL;

    // Theme toggle
    document.addEventListener('click', e => {
        const btn = e.target.closest('#theme-toggle');
        if (!btn) { return; }
        const html = document.documentElement;
        const next = html.getAttribute('data-bs-theme') === 'dark' ? 'light' : 'dark';
        html.setAttribute('data-bs-theme', next);
        try { localStorage.setItem('iipl-theme', next); } catch (err) { /* ignore */ }
        IIPL.onThemeChange.forEach(fn => { try { fn(next); } catch (err) { console.error(err); } });
    });

    // Mobile sidebar
    const sidebar = document.getElementById('sidebar');
    const backdrop = document.getElementById('sidebar-backdrop');
    const toggle = document.getElementById('sidebar-toggle');
    if (toggle && sidebar && backdrop) {
        const close = () => { sidebar.classList.remove('open'); backdrop.classList.remove('open'); };
        toggle.addEventListener('click', () => { sidebar.classList.add('open'); backdrop.classList.add('open'); });
        backdrop.addEventListener('click', close);
    }

    // IST clock in the top bar
    const clock = document.querySelector('#ist-clock span');
    if (clock) {
        const tick = () => { clock.textContent = fmtTime.format(new Date()); };
        tick();
        setInterval(tick, 15000);
    }

    // Confirm dialogs for destructive forms: <form data-confirm="...">
    document.addEventListener('submit', e => {
        const form = e.target;
        if (form instanceof HTMLFormElement && form.dataset.confirm && !window.confirm(form.dataset.confirm)) { e.preventDefault(); }
    });

    // Auto-hide flash messages
    document.querySelectorAll('.flash').forEach(el => setTimeout(() => { el.style.transition = 'opacity .4s'; el.style.opacity = '0'; setTimeout(() => el.remove(), 400); }, 7000));

    // Format any server-rendered UTC times: <time data-utc="2026-12-14T04:30:00Z" data-fmt="time|datetime">
    document.querySelectorAll('time[data-utc]').forEach(el => {
        const d = parseUtc(el.dataset.utc);
        if (d) { el.textContent = el.dataset.fmt === 'datetime' ? fmtShort.format(d) + ', ' + fmtTime.format(d) : fmtTime.format(d); }
    });

    // Teams unread badge in sidebar
    const teamsBadge = document.getElementById('teams-unread-badge');
    function updateTeamsBadge(count) {
        if (!teamsBadge) { return; }
        const n = Math.max(0, Number(count) || 0);
        teamsBadge.textContent = n > 99 ? '99+' : String(n);
        teamsBadge.classList.toggle('d-none', n === 0);
    }
    async function refreshTeamsUnread() {
        if (!teamsBadge) { return; }
        const res = await api('/web-api/teams/unread-count');
        if (res.ok && typeof res.data === 'number') { updateTeamsBadge(res.data); }
    }
    IIPL.updateTeamsBadge = updateTeamsBadge;
    IIPL.refreshTeamsUnread = refreshTeamsUnread;
    if (teamsBadge) { refreshTeamsUnread(); }

    icons();
})();
