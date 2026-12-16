// Month calendar used by "Apply for leave" and "Leave calendar". Data comes from /web-api/leave/calendar,
// which already limits what the viewer may see (own leave, or everyone's for HR and approvers).
(function () {
    'use strict';
    const { api, escapeHtml, icons } = window.IIPL;
    const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];
    const DOW = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];
    const STATUS_CLASS = { Approved: 'lv-approved', Pending: 'lv-pending', Rejected: 'lv-rejected', Cancelled: 'lv-cancelled' };

    function pad(n) { return String(n).padStart(2, '0'); }
    function iso(y, m, d) { return y + '-' + pad(m) + '-' + pad(d); }
    function todayIst() { return new Date().toLocaleDateString('en-CA', { timeZone: 'Asia/Kolkata' }); }

    /**
     * opts: { root, everyone(): bool, filters(): {holidays, offs, birthdays, approved, pending, rejected},
     *         selectable: bool, onDayClick(day), decorate(day) -> {classes: [], blocked: bool, label: string}, onLoaded(data), maxChips }
     */
    function create(opts) {
        const root = opts.root;
        const $ = sel => root.querySelector(sel);
        const grid = $('#cal-grid'), title = $('#cal-title'), monthSel = $('#cal-month'), yearSel = $('#cal-year');
        const parts = todayIst().split('-');
        const state = { year: Number(parts[0]), month: Number(parts[1]), data: null, seq: 0 };

        if (monthSel) { monthSel.innerHTML = MONTHS.map((m, i) => '<option value="' + (i + 1) + '">' + m + '</option>').join(''); }
        if (yearSel) {
            const y = state.year;
            let html = '';
            for (let v = y - 2; v <= y + 1; v++) { html += '<option value="' + v + '">' + v + '</option>'; }
            yearSel.innerHTML = html;
        }

        function chip(cls, text, half, titleText) {
            return '<span class="lv-chip ' + cls + (half ? ' half' : '') + '" title="' + escapeHtml(titleText || text) + '">' + escapeHtml(text) + '</span>';
        }

        function leaveLabel(l, everyone) {
            const half = l.half === 'FirstHalf' ? ' (1st half)' : l.half === 'SecondHalf' ? ' (2nd half)' : '';
            return (everyone && !l.isOwn ? l.employeeName + ' · ' : '') + l.leaveType + half;
        }

        function visibleItems(day) {
            const f = opts.filters ? opts.filters() : {};
            const show = k => f[k] !== false;
            const everyone = !!(state.data && state.data.showsEveryone);
            const items = [];
            if (show('holidays')) {
                day.holidays.forEach(h => items.push(chip('lv-holiday', h.name + (h.isOptional ? ' (optional)' : ''), false)));
            }
            if (show('birthdays')) {
                day.birthdays.forEach(b => items.push(chip('lv-birthday', '🎂 ' + b.name, false, 'Birthday – ' + b.name)));
            }
            day.leaves.forEach(l => {
                const key = l.status === 'Approved' ? 'approved' : l.status === 'Pending' ? 'pending' : 'rejected';
                if (!show(key)) { return; }
                const text = leaveLabel(l, everyone);
                items.push(chip(STATUS_CLASS[l.status] || 'lv-cancelled', text, !!l.half, text + ' – ' + l.status + ' (' + l.applicationNumber + ')'));
            });
            return items;
        }

        function render() {
            const data = state.data;
            if (!data) { return; }
            if (title) { title.textContent = MONTHS[state.month - 1] + ' ' + state.year; }
            if (monthSel) { monthSel.value = String(state.month); }
            if (yearSel) {
                if (!Array.from(yearSel.options).some(o => o.value === String(state.year))) {
                    yearSel.insertAdjacentHTML('beforeend', '<option value="' + state.year + '">' + state.year + '</option>');
                }
                yearSel.value = String(state.year);
            }
            const f = opts.filters ? opts.filters() : {};
            const maxChips = opts.maxChips || 3;
            const first = new Date(state.year, state.month - 1, 1).getDay();
            let html = DOW.map(d => '<div class="cal-head">' + d + '</div>').join('');
            for (let i = 0; i < first; i++) { html += '<div class="cal-day empty" aria-hidden="true"></div>'; }
            data.days.forEach(day => {
                const deco = opts.decorate ? (opts.decorate(day) || {}) : {};
                const offShown = f.offs !== false;
                const classes = ['cal-day'];
                if (day.isWeeklyOff) { classes.push(offShown ? 'off' : 'hidden-off'); }
                if (day.holidays.some(h => !h.isOptional) && f.holidays !== false) { classes.push('holiday'); }
                if (day.isToday) { classes.push('today'); }
                (deco.classes || []).forEach(c => classes.push(c));
                if (deco.blocked) { classes.push('blocked'); }
                const items = visibleItems(day);
                const shown = items.slice(0, maxChips).join('');
                const more = items.length > maxChips ? '<span class="lv-more">+' + (items.length - maxChips) + ' more</span>' : '';
                const dayNum = Number(day.date.slice(8, 10));
                const aria = escapeHtml(new Date(day.date + 'T00:00:00').toLocaleDateString('en-IN', { weekday: 'long', day: 'numeric', month: 'long' })
                    + (day.isWeeklyOff ? ', weekly off' : '') + (deco.label ? ', ' + deco.label : ''));
                const interactive = opts.selectable || opts.onDayClick;
                html += '<div class="' + classes.join(' ') + '" data-date="' + day.date + '"' + (interactive ? ' tabindex="0" role="gridcell"' : '')
                    + ' aria-label="' + aria + '"' + (deco.blocked ? ' aria-disabled="true"' : '') + '>'
                    + '<div class="n"><span>' + dayNum + '</span>' + (day.isWeeklyOff && offShown ? '<span class="faint" style="font-size:.62rem">Off</span>' : '') + '</div>'
                    + shown + more + '</div>';
            });
            grid.innerHTML = html;
            icons();
        }

        async function load(year, month) {
            if (year) { state.year = year; }
            if (month) { state.month = month; }
            const seq = ++state.seq;
            const everyone = opts.everyone ? opts.everyone() : false;
            const r = await api('/web-api/leave/calendar?year=' + state.year + '&month=' + state.month + (everyone ? '&everyone=true' : ''));
            if (seq !== state.seq) { return; }
            if (!r.ok) {
                grid.innerHTML = '<div class="alert alert-danger" style="grid-column:1/-1"><i data-lucide="circle-alert"></i><div>' + escapeHtml(r.error || 'Could not load the calendar.') + '</div></div>';
                icons();
                return;
            }
            state.data = r.data;
            render();
            if (opts.onLoaded) { opts.onLoaded(r.data); }
        }

        function shift(delta) {
            let m = state.month + delta, y = state.year;
            if (m < 1) { m = 12; y--; }
            if (m > 12) { m = 1; y++; }
            load(y, m);
        }

        function dayFor(date) { return state.data ? state.data.days.find(d => d.date === date) : null; }

        function activate(el) {
            if (!el || el.classList.contains('empty') || el.getAttribute('aria-disabled') === 'true') { return; }
            const day = dayFor(el.dataset.date);
            if (day && opts.onDayClick) { opts.onDayClick(day); }
        }

        grid.addEventListener('click', e => activate(e.target.closest('.cal-day')));
        grid.addEventListener('keydown', e => {
            if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); activate(e.target.closest('.cal-day')); }
        });
        const prev = $('#cal-prev'), next = $('#cal-next'), today = $('#cal-today');
        if (prev) { prev.addEventListener('click', () => shift(-1)); }
        if (next) { next.addEventListener('click', () => shift(1)); }
        if (today) { today.addEventListener('click', () => { const p = todayIst().split('-'); load(Number(p[0]), Number(p[1])); }); }
        if (monthSel) { monthSel.addEventListener('change', () => load(state.year, Number(monthSel.value))); }
        if (yearSel) { yearSel.addEventListener('change', () => load(Number(yearSel.value), state.month)); }

        return { load, render, shift, state, dayFor, iso };
    }

    window.IIPL.LeaveCalendar = { create, todayIst, iso, MONTHS };
})();
