// Phase 2 Step 9: workload analytics charts. Data comes from /web-api/workload (same filter as the page).
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    const page = $('workload-page');
    if (!page || typeof echarts === 'undefined') { return; }
    const { api, cssVar } = window.IIPL;
    const charts = {};
    const chart = id => (charts[id] ??= echarts.init($(id), null, { renderer: 'canvas' }));
    window.addEventListener('resize', () => Object.values(charts).forEach(c => c.resize()));
    const k = () => ({
        text: cssVar('--text-2'), grid: cssVar('--border'), success: cssVar('--success'), warning: cssVar('--warning'), danger: cssVar('--danger'),
        info: cssVar('--info'), accent: cssVar('--accent'), muted: cssVar('--text-3')
    });
    const empty = (id, text) => {
        chart(id).clear();
        chart(id).setOption({ title: { text, left: 'center', top: 'middle', textStyle: { color: k().muted, fontSize: 13, fontWeight: 400 } } });
    };
    let data = null;

    async function load() {
        const dep = page.dataset.department;
        const r = await api('/web-api/workload' + (dep ? '?departmentId=' + encodeURIComponent(dep) : ''));
        if (!r.ok) { IIPL.toast(r.error, 'error'); return; }
        data = r.data;
        render();
    }

    function render() {
        const c = k(), d = data, limits = d.limits;
        const people = d.employees.filter(e => e.level !== 'Unassigned').slice(0, 25);
        if (people.length === 0) { empty('wl-chart-employees', 'No assigned work'); } else {
            const names = people.map(e => e.name);
            chart('wl-chart-employees').setOption({
                grid: { left: 8, right: 16, top: 44, bottom: 8, containLabel: true },
                tooltip: {
                    trigger: 'axis', axisPointer: { type: 'shadow' },
                    formatter: a => {
                        const e = people[a[0].dataIndex];
                        return `<strong>${IIPL.escapeHtml(e.name)}</strong><br>${e.openTasks} open task(s) · ${e.remainingHours} h left` +
                            `<br>${e.activeProjects} project(s) · ${e.activeModules} module(s)<br>${IIPL.escapeHtml(e.level)} (${Math.round(e.loadRatio * 100)}%)` +
                            (e.flags.length ? `<br><span style="color:${c.warning}">${IIPL.escapeHtml(e.flags.join(', '))}</span>` : '');
                    }
                },
                legend: { top: 0, left: 'center', textStyle: { color: c.text }, icon: 'roundRect', itemWidth: 10, itemHeight: 6 },
                xAxis: { type: 'category', data: names, axisLabel: { color: c.text, interval: 0, rotate: names.length > 6 ? 30 : 0 }, axisLine: { lineStyle: { color: c.grid } } },
                yAxis: [{ type: 'value', minInterval: 1, name: 'tasks', nameTextStyle: { color: c.text }, splitLine: { lineStyle: { color: c.grid } }, axisLabel: { color: c.text } },
                    { type: 'value', name: 'hours', nameTextStyle: { color: c.text }, splitLine: { show: false }, axisLabel: { color: c.text, formatter: '{value} h' } }],
                series: [
                    {
                        name: 'Open tasks', type: 'bar', barMaxWidth: 22,
                        data: people.map(e => ({ value: e.openTasks, itemStyle: { color: e.openTasks > limits.maxOpenTasks ? c.danger : c.accent, borderRadius: [4, 4, 0, 0] } })),
                        markLine: { symbol: 'none', silent: true, lineStyle: { color: c.danger, type: 'dashed' }, label: { color: c.danger, formatter: `${limits.maxOpenTasks} tasks` }, data: [{ yAxis: limits.maxOpenTasks }] }
                    },
                    {
                        name: 'Estimated hours left', type: 'bar', yAxisIndex: 1, barMaxWidth: 22,
                        data: people.map(e => ({ value: e.remainingHours, itemStyle: { color: e.remainingHours > limits.maxPendingHours ? c.danger : c.warning, borderRadius: [4, 4, 0, 0] } })),
                        markLine: { symbol: 'none', silent: true, lineStyle: { color: c.warning, type: 'dashed' }, label: { color: c.warning, formatter: `${limits.maxPendingHours} h` }, data: [{ yAxis: limits.maxPendingHours }] }
                    }]
            }, true);
        }

        const levels = ['Overloaded', 'High', 'Normal', 'Light', 'Unassigned'];
        const colors = { Overloaded: c.danger, High: c.warning, Normal: c.success, Light: c.accent, Unassigned: c.muted };
        const counts = levels.map(l => ({ name: l, value: d.employees.filter(e => e.level === l).length, itemStyle: { color: colors[l] } })).filter(x => x.value > 0);
        if (counts.length === 0) { empty('wl-chart-levels', 'No employees'); } else {
            chart('wl-chart-levels').setOption({
                tooltip: { trigger: 'item' }, legend: { bottom: 0, textStyle: { color: c.text }, icon: 'circle', itemWidth: 8 },
                series: [{ type: 'pie', radius: ['52%', '76%'], center: ['50%', '44%'], label: { show: true, color: c.text, formatter: '{c}' }, data: counts }]
            }, true);
        }

        const deps = d.departments;
        if (deps.length === 0) { empty('wl-chart-departments', 'No departments'); } else {
            chart('wl-chart-departments').setOption({
                grid: { left: 8, right: 16, top: 32, bottom: 8, containLabel: true },
                tooltip: {
                    trigger: 'axis', axisPointer: { type: 'shadow' },
                    formatter: a => {
                        const x = deps[a[0].dataIndex];
                        return `<strong>${IIPL.escapeHtml(x.department)}</strong> · ${x.employees} people<br>open tasks ${x.minOpenTasks}–${x.maxOpenTasks}, average ${x.averageOpenTasks}` +
                            `<br>variation ${x.coefficientOfVariation}${x.isUneven ? ` <span style="color:${c.danger}">uneven</span>` : ''}` +
                            (x.busiest ? `<br>busiest ${IIPL.escapeHtml(x.busiest)} · lightest ${IIPL.escapeHtml(x.lightest)}` : '');
                    }
                },
                legend: { top: 0, right: 0, textStyle: { color: c.text }, icon: 'roundRect', itemWidth: 10, itemHeight: 6 },
                xAxis: { type: 'category', data: deps.map(x => x.department), axisLabel: { color: c.text, interval: 0 }, axisLine: { lineStyle: { color: c.grid } } },
                yAxis: { type: 'value', minInterval: 1, splitLine: { lineStyle: { color: c.grid } }, axisLabel: { color: c.text } },
                series: [
                    { name: 'Lowest', type: 'bar', barMaxWidth: 18, data: deps.map(x => x.minOpenTasks), itemStyle: { color: c.accent, borderRadius: [4, 4, 0, 0] } },
                    { name: 'Average', type: 'bar', barMaxWidth: 18, data: deps.map(x => x.averageOpenTasks), itemStyle: { color: c.info, borderRadius: [4, 4, 0, 0] } },
                    { name: 'Highest', type: 'bar', barMaxWidth: 18, data: deps.map(x => ({ value: x.maxOpenTasks, itemStyle: { color: x.isUneven ? c.danger : c.warning, borderRadius: [4, 4, 0, 0] } })) }]
            }, true);
        }
    }

    // Re-colour the charts when the light/dark theme changes.
    new MutationObserver(() => { if (data) { render(); } }).observe(document.documentElement, { attributes: true, attributeFilter: ['data-bs-theme'] });
    load();
})();
