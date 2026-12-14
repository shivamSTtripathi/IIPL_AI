// Management dashboard: KPIs, charts and the live activity table. All data is scoped on the server.
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    if (!$('mgmt-page')) { return; }
    const { api, escapeHtml, time, minutesToHm, statusPill, cssVar } = window.IIPL;

    const todayIst = new Date().toLocaleDateString('en-CA', { timeZone: 'Asia/Kolkata' });
    $('f-date').value = todayIst;
    $('f-date').max = todayIst;

    const charts = {};
    function chart(id) {
        if (!charts[id]) { charts[id] = echarts.init($(id), null, { renderer: 'canvas' }); }
        return charts[id];
    }
    window.addEventListener('resize', () => Object.values(charts).forEach(c => c.resize()));

    function palette() {
        return {
            text: cssVar('--text-2'), grid: cssVar('--border'), success: cssVar('--success'), warning: cssVar('--warning'),
            danger: cssVar('--danger'), info: cssVar('--info'), accent: cssVar('--accent'), muted: cssVar('--text-3'), surface: cssVar('--surface')
        };
    }

    function params() {
        const p = new URLSearchParams();
        if ($('f-date').value) { p.set('date', $('f-date').value); }
        if ($('f-dept').value) { p.set('departmentId', $('f-dept').value); }
        return p;
    }

    let lastSummary = null, lastTrend = null, lastDept = null;

    async function loadSummary() {
        const r = await api('/web-api/dashboard/summary?' + params());
        if (!r.ok) { IIPL.toast(r.error, 'error'); return; }
        const s = r.data;
        lastSummary = s;
        $('scope-label').textContent = 'Scope: ' + s.scopeLabel;
        $('k-total').textContent = s.totalEmployees;
        $('k-present').textContent = s.present;
        const working = s.totalEmployees - s.onWeeklyOff;
        $('k-present-pct').textContent = working > 0 ? Math.round(100 * s.present / working) + '% of working staff' : '';
        $('k-late').textContent = s.late;
        $('k-halfday').textContent = s.halfDay + ' half day';
        $('k-absent').textContent = s.absent;
        $('k-notyet').textContent = s.isToday ? s.notYetCheckedIn + ' not yet checked in' : '';
        $('k-office').textContent = s.isToday ? s.currentlyInOffice : '—';
        $('k-off').textContent = s.onWeeklyOff + ' on weekly off';
        $('k-field').textContent = s.currentlyInField;
        $('k-review').textContent = s.pendingApprovals + ' visits to review · ' + s.flaggedForReview + ' flagged';
        $('updated-at').textContent = 'Updated ' + time(new Date().toISOString());
        renderMix();
    }

    function renderMix() {
        const s = lastSummary; if (!s) { return; }
        const c = palette();
        const onTime = Math.max(0, s.present - s.late - s.halfDay);
        chart('chart-mix').setOption({
            tooltip: { trigger: 'item' },
            legend: { bottom: 0, textStyle: { color: c.text }, icon: 'circle', itemWidth: 8 },
            series: [{
                type: 'pie', radius: ['55%', '78%'], center: ['50%', '44%'], avoidLabelOverlap: true,
                itemStyle: { borderColor: c.surface, borderWidth: 3, borderRadius: 6 },
                label: { show: true, position: 'center', formatter: () => s.present + '\npresent', color: cssVar('--text'), fontSize: 18, fontWeight: 700, lineHeight: 24 },
                data: [
                    { value: onTime, name: 'On time', itemStyle: { color: c.success } },
                    { value: s.late, name: 'Late', itemStyle: { color: c.warning } },
                    { value: s.halfDay, name: 'Half day', itemStyle: { color: '#fb923c' } },
                    { value: s.absent, name: 'Absent', itemStyle: { color: c.danger } },
                    { value: s.notYetCheckedIn, name: 'Not yet in', itemStyle: { color: c.muted } },
                    { value: s.onWeeklyOff, name: 'Weekly off', itemStyle: { color: cssVar('--surface-3') } }
                ]
            }]
        }, true);
    }

    async function loadTrend() {
        const p = new URLSearchParams({ days: $('f-days').value });
        if ($('f-dept').value) { p.set('departmentId', $('f-dept').value); }
        const r = await api('/web-api/dashboard/trend?' + p);
        if (!r.ok) { return; }
        lastTrend = r.data;
        renderTrend();
    }

    function renderTrend() {
        const t = lastTrend; if (!t) { return; }
        const c = palette();
        const line = (name, key, color, area) => ({
            name, type: 'line', smooth: 0.25, symbol: 'none', data: t.map(x => x[key]), lineStyle: { width: 2.5, color },
            itemStyle: { color }, areaStyle: area ? { color: new echarts.graphic.LinearGradient(0, 0, 0, 1, [{ offset: 0, color: color + '55' }, { offset: 1, color: color + '00' }]) } : undefined
        });
        chart('chart-trend').setOption({
            tooltip: { trigger: 'axis' },
            legend: { top: 0, right: 0, textStyle: { color: c.text }, icon: 'roundRect', itemWidth: 10, itemHeight: 4 },
            grid: { left: 36, right: 12, top: 36, bottom: 28 },
            xAxis: { type: 'category', data: t.map(x => IIPL.shortDate(x.date)), axisLine: { lineStyle: { color: c.grid } }, axisLabel: { color: c.text } },
            yAxis: { type: 'value', minInterval: 1, splitLine: { lineStyle: { color: c.grid } }, axisLabel: { color: c.text } },
            series: [line('Present', 'present', c.success, true), line('Late', 'late', c.warning), line('Absent', 'absent', c.danger), line('Field', 'fieldDuty', c.info)]
        }, true);
    }

    async function loadDepartments() {
        const p = new URLSearchParams();
        if ($('f-date').value) { p.set('date', $('f-date').value); }
        const r = await api('/web-api/dashboard/departments?' + p);
        if (!r.ok) { return; }
        lastDept = r.data;
        renderDept();
    }

    function renderDept() {
        const d = lastDept; if (!d) { return; }
        const c = palette();
        const bar = (name, key, color) => ({ name, type: 'bar', stack: 'a', barMaxWidth: 34, data: d.map(x => x[key]), itemStyle: { color, borderRadius: 3 } });
        chart('chart-dept').setOption({
            tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' } },
            legend: { top: 0, right: 0, textStyle: { color: c.text }, icon: 'circle', itemWidth: 8 },
            grid: { left: 36, right: 12, top: 34, bottom: 30 },
            xAxis: { type: 'category', data: d.map(x => x.department), axisLabel: { color: c.text, interval: 0, overflow: 'truncate', width: 90 }, axisLine: { lineStyle: { color: c.grid } } },
            yAxis: { type: 'value', minInterval: 1, splitLine: { lineStyle: { color: c.grid } }, axisLabel: { color: c.text } },
            series: [
                { ...bar('On time', 'onTime', c.success), data: d.map(x => Math.max(0, x.present - x.late)) },
                bar('Late', 'late', c.warning),
                bar('Absent', 'absent', c.danger)
            ]
        }, true);
    }

    function locationCell(r) {
        if (!r.lastGeofenceStatus) { return '<span class="faint">—</span>'; }
        const map = { Inside: ['pill-success', 'Inside'], Outside: ['pill-danger', 'Outside'], Unknown: ['pill-muted', 'Unverified'], NotApplicable: ['pill-muted', 'N/A'] };
        const m = map[r.lastGeofenceStatus] || ['pill-muted', r.lastGeofenceStatus];
        const dist = r.lastDistanceMeters != null ? ' <span class="faint small">' + Math.round(r.lastDistanceMeters) + ' m</span>' : '';
        return '<span class="pill ' + m[0] + ' no-dot">' + m[1] + '</span>' + dist;
    }

    function workedCell(x) {
        let m = x.workedMinutes || 0;
        if (x.isCheckedIn && x.lastActivityUtc) { m += Math.max(0, (Date.now() - IIPL.parseUtc(x.lastActivityUtc).getTime()) / 60000); }
        return m > 0 ? minutesToHm(m) : '—';
    }

    async function loadLive() {
        const p = params();
        if ($('f-status').value) { p.set('status', $('f-status').value); }
        if ($('f-search').value.trim()) { p.set('search', $('f-search').value.trim()); }
        const r = await api('/web-api/dashboard/live?' + p);
        const body = $('live-body');
        if (!r.ok) { body.innerHTML = '<tr><td colspan="9" class="text-danger">' + escapeHtml(r.error) + '</td></tr>'; return; }
        if (!r.data.length) { body.innerHTML = '<tr><td colspan="9"><div class="empty-state"><i data-lucide="search-x"></i><div>No employees match these filters.</div></div></td></tr>'; IIPL.icons(); return; }
        body.innerHTML = r.data.map(x => {
            const initials = x.employeeName.split(' ').filter(Boolean).slice(0, 2).map(s => s[0].toUpperCase()).join('');
            const st = x.isCheckedIn && x.method === 'Field' ? 'InField' : x.status;
            const flag = x.hasRiskFlags ? ' <span class="pill pill-danger no-dot" title="Needs review: location or device signals were unusual">Review</span>' : '';
            const late = x.lateMinutes > 0 ? '<div class="faint small">' + x.lateMinutes + ' min late</div>' : '';
            return '<tr><td><div class="person"><span class="avatar sm">' + escapeHtml(initials) + '</span><div><strong>' + escapeHtml(x.employeeName) + '</strong><small>' +
                escapeHtml(x.employeeCode) + ' · ' + escapeHtml(x.designation) + '</small></div></div></td>' +
                '<td>' + escapeHtml(x.department) + '</td><td>' + statusPill(st) + flag + late + '</td>' +
                '<td>' + time(x.checkInUtc) + '</td><td>' + (x.isCheckedIn ? '<span class="pill pill-accent">Working</span>' : time(x.checkOutUtc)) + '</td>' +
                '<td>' + workedCell(x) + '</td><td>' + locationCell(x) + '</td>' +
                '<td class="small">' + escapeHtml(x.fieldAssignment || '—') + '</td>' +
                '<td><a class="btn btn-ghost btn-sm" href="/Attendance/Employee/' + x.employeeId + '" title="View attendance"><i data-lucide="arrow-up-right"></i></a></td></tr>';
        }).join('');
        IIPL.icons();
    }

    function loadAll() { loadSummary(); loadTrend(); loadDepartments(); loadLive(); }

    let searchTimer;
    $('f-search').addEventListener('input', () => { clearTimeout(searchTimer); searchTimer = setTimeout(loadLive, 300); });
    $('f-status').addEventListener('change', loadLive);
    $('f-days').addEventListener('change', loadTrend);
    $('f-date').addEventListener('change', loadAll);
    $('f-dept').addEventListener('change', loadAll);
    $('refresh').addEventListener('click', loadAll);
    IIPL.onThemeChange.push(() => { renderMix(); renderTrend(); renderDept(); });

    // Live updates: debounce bursts of punches into one refresh.
    let liveTimer;
    if (IIPL.realtime) {
        IIPL.realtime.on(msg => {
            if ($('f-date').value !== todayIst) { return; }
            clearTimeout(liveTimer);
            liveTimer = setTimeout(() => { loadSummary(); loadLive(); }, 800);
            const verbs = { CheckIn: 'punched in', CheckOut: 'punched out', FieldCheckIn: 'checked in at a field visit', FieldCheckOut: 'finished a field visit' };
            IIPL.toast(msg.employeeName + ' ' + (verbs[msg.action] || 'updated attendance'), 'info');
        });
    }
    // Fallback refresh if live updates are unavailable.
    setInterval(() => { if (!IIPL.realtime || !IIPL.realtime.connected) { loadSummary(); loadLive(); } }, 60000);

    loadAll();
})();
