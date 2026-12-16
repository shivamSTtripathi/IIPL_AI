// Unified leave calendar with show/hide filters and a day panel.
(function () {
    'use strict';
    const root = document.getElementById('leave-calendar');
    if (!root) { return; }
    const { escapeHtml, icons } = window.IIPL;
    const $ = id => document.getElementById(id);
    const everyoneBox = $('cal-everyone');
    const canApply = root.dataset.canApply === '1';
    const STATUS_CLASS = { Approved: 'lv-approved', Pending: 'lv-pending', Rejected: 'lv-rejected', Cancelled: 'lv-cancelled' };
    let selected = null;

    function filters() {
        const f = {};
        root.querySelectorAll('[data-filter]').forEach(cb => { f[cb.dataset.filter] = cb.checked; });
        return f;
    }

    function showDay(day) {
        selected = day.date;
        const when = new Date(day.date + 'T00:00:00').toLocaleDateString('en-IN', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' });
        $('day-title').textContent = when;
        const parts = [];
        if (day.isWeeklyOff) { parts.push('<span class="lv-chip lv-off">Weekly off</span>'); }
        day.holidays.forEach(h => parts.push('<span class="lv-chip lv-holiday">' + escapeHtml(h.name) + (h.isOptional ? ' (optional)' : '') + '</span>'));
        day.birthdays.forEach(b => parts.push('<span class="lv-chip lv-birthday">🎂 Birthday – ' + escapeHtml(b.name) + '</span>'));
        day.leaves.forEach(l => {
            const half = l.half === 'FirstHalf' ? ' · first half' : l.half === 'SecondHalf' ? ' · second half' : '';
            const who = l.isOwn ? 'You' : escapeHtml(l.employeeName);
            const link = l.isOwn ? '<a href="/Leave/Details/' + encodeURIComponent(l.applicationId) + '">' + escapeHtml(l.applicationNumber) + '</a>' : escapeHtml(l.applicationNumber);
            parts.push('<span class="lv-chip ' + (STATUS_CLASS[l.status] || '') + '">' + who + ': ' + escapeHtml(l.leaveType) + half + ' – ' + escapeHtml(l.status) + '<br><small>' + link + '</small></span>');
        });
        let html = parts.length ? parts.join('') : '<div class="faint">Nothing on this day.</div>';
        if (canApply && !day.isWeeklyOff && !day.holidays.some(h => !h.isOptional)) {
            html += '<a class="btn btn-primary btn-sm w-100 mt-2" href="/Leave/Apply?date=' + day.date + '"><i data-lucide="calendar-plus"></i> Apply for leave on this day</a>';
        }
        $('day-body').innerHTML = html;
        $('day-body').classList.remove('faint', 'small');
        icons();
    }

    const cal = window.IIPL.LeaveCalendar.create({
        root,
        maxChips: 4,
        filters,
        everyone: () => !!(everyoneBox && everyoneBox.checked),
        decorate: day => ({ classes: day.date === selected ? ['range-edge'] : [] }),
        onDayClick: day => { showDay(day); cal.render(); },
        onLoaded: data => {
            $('everyone-wrap').classList.toggle('d-none', !data.canSeeEveryone);
            const day = selected && data.days.find(d => d.date === selected);
            if (day) { showDay(day); }
        },
    });

    root.querySelectorAll('[data-filter]').forEach(cb => cb.addEventListener('change', () => cal.render()));
    if (everyoneBox) { everyoneBox.addEventListener('change', () => cal.load()); }
    cal.load();
})();
