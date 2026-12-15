// Phase 2: project monitoring panel on the management dashboard. Independent of management.js (attendance).
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    if (!$('project-stats') || typeof echarts === 'undefined') { return; }
    const { api, cssVar } = window.IIPL;
    const charts = {};
    const chart = id => (charts[id] ??= echarts.init($(id), null, { renderer: 'canvas' }));
    window.addEventListener('resize', () => Object.values(charts).forEach(c => c.resize()));
    const c = () => ({
        text: cssVar('--text-2'), grid: cssVar('--border'), success: cssVar('--success'), warning: cssVar('--warning'), danger: cssVar('--danger'),
        info: cssVar('--info'), accent: cssVar('--accent'), muted: cssVar('--text-3')
    });
    const set = (id, v) => { $(id).textContent = v; };
    const pct = v => v === null || v === undefined ? '—' : v + '%';
    const empty = (id, text) => { chart(id).clear(); chart(id).setOption({ title: { text, left: 'center', top: 'middle', textStyle: { color: c().muted, fontSize: 13, fontWeight: 400 } } }); };

    async function load() {
        const [summary, projects, employees] = await Promise.all([
            api('/web-api/project-dashboard/summary'), api('/web-api/project-dashboard/projects'), api('/web-api/project-dashboard/employees?take=10')]);
        if (!summary.ok) { IIPL.toast(summary.error, 'error'); return; }
        const s = summary.data, p = s.projects, t = s.tasks, e = s.employees, k = c();

        set('ps-projects', p.total);
        set('ps-projects-sub', `${p.inProgress} in progress · ${p.onHold} on hold · ${p.blocked} blocked · ${p.completed} done`);
        set('ps-progress', pct(s.overallProgress));
        set('ps-progress-sub', `projects done ${pct(s.projectCompletionPercent)} · modules done ${pct(s.moduleCompletionPercent)}`);
        set('ps-tasks', `${t.completed}/${t.total - t.cancelled}`);
        set('ps-tasks-sub', `${t.inProgress} in progress · ${t.pending} pending`);
        set('ps-risk', `${t.overdue} / ${t.blocked}`);
        set('ps-risk-sub', `${e.withOverdueTasks} employee(s) with overdue tasks`);
        set('ps-assigned', `${e.assigned}/${e.inScope}`);
        set('ps-assigned-sub', `${e.withoutAssignment} without a project`);
        set('ps-multi', e.multipleProjects);
        set('ps-multi-sub', `on 2+ projects · ${e.multipleModules} on 2+ modules`);

        if (t.total === 0) { empty('ps-chart-status', 'No tasks yet'); } else {
            chart('ps-chart-status').setOption({
                tooltip: { trigger: 'item' }, legend: { bottom: 0, textStyle: { color: k.text }, icon: 'circle', itemWidth: 8 },
                series: [{
                    type: 'pie', radius: ['55%', '78%'], center: ['50%', '44%'], label: { show: false }, data: [
                        { name: 'Completed', value: t.completed, itemStyle: { color: k.success } },
                        { name: 'In progress', value: t.inProgress, itemStyle: { color: k.accent } },
                        { name: 'Pending', value: t.pending, itemStyle: { color: k.info } },
                        { name: 'Blocked', value: t.blocked, itemStyle: { color: k.danger } },
                        { name: 'Cancelled', value: t.cancelled, itemStyle: { color: k.muted } }]
                }]
            }, true);
        }

        const pr = projects.ok ? projects.data : [];
        if (pr.length === 0) { empty('ps-chart-projects', 'No open projects'); } else {
            chart('ps-chart-projects').setOption({
                grid: { left: 8, right: 24, top: 8, bottom: 8, containLabel: true },
                tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' }, formatter: a => `${pr[a[0].dataIndex].name}<br>${a[0].value ?? 'no tasks'}${a[0].value === null ? '' : '%'} · ${pr[a[0].dataIndex].overdue} overdue` },
                xAxis: { type: 'value', max: 100, splitLine: { lineStyle: { color: k.grid } }, axisLabel: { color: k.text, formatter: '{value}%' } },
                yAxis: { type: 'category', inverse: true, data: pr.map(x => x.code), axisLabel: { color: k.text }, axisLine: { lineStyle: { color: k.grid } } },
                series: [{ type: 'bar', barMaxWidth: 18, data: pr.map(x => ({ value: x.progress, itemStyle: { color: x.overdue > 0 ? k.warning : k.accent, borderRadius: 4 } })),
                    label: { show: true, position: 'right', color: k.text, formatter: a => a.value === null || a.value === undefined ? 'no tasks' : a.value + '%' } }]
            }, true);
        }

        const em = employees.ok ? employees.data : [];
        if (em.length === 0) { empty('ps-chart-workload', 'No assigned work'); empty('ps-chart-contribution', 'No contributions yet'); return; }
        const names = em.map(x => x.name);
        const bars = (id, a, b) => chart(id).setOption({
            grid: { left: 8, right: 16, top: 28, bottom: 8, containLabel: true }, tooltip: { trigger: 'axis', axisPointer: { type: 'shadow' } },
            legend: { top: 0, right: 0, textStyle: { color: k.text }, icon: 'roundRect', itemWidth: 10, itemHeight: 6 },
            xAxis: { type: 'category', data: names, axisLabel: { color: k.text, interval: 0, rotate: names.length > 6 ? 30 : 0 }, axisLine: { lineStyle: { color: k.grid } } },
            yAxis: [{ type: 'value', minInterval: 1, splitLine: { lineStyle: { color: k.grid } }, axisLabel: { color: k.text } },
                { type: 'value', splitLine: { show: false }, axisLabel: { color: k.text, formatter: '{value} h' } }],
            series: [a, b]
        }, true);
        bars('ps-chart-workload',
            { name: 'Open tasks', type: 'bar', barMaxWidth: 22, data: em.map(x => x.openTasks), itemStyle: { color: k.accent, borderRadius: [4, 4, 0, 0] } },
            { name: 'Remaining hours', type: 'bar', yAxisIndex: 1, barMaxWidth: 22, data: em.map(x => x.remainingHours), itemStyle: { color: k.warning, borderRadius: [4, 4, 0, 0] } });
        bars('ps-chart-contribution',
            { name: 'Tasks completed', type: 'bar', barMaxWidth: 22, data: em.map(x => x.completedLast30Days), itemStyle: { color: k.success, borderRadius: [4, 4, 0, 0] } },
            { name: 'Hours logged', type: 'bar', yAxisIndex: 1, barMaxWidth: 22, data: em.map(x => x.hoursLast30Days), itemStyle: { color: k.info, borderRadius: [4, 4, 0, 0] } });
    }

    // Step 7: critical dependencies, bottlenecks and critical employees.
    async function loadDependencies() {
        const r = await api('/web-api/project-dashboard/dependencies?take=6');
        if (!r.ok) { $('ps-bottlenecks').textContent = r.error; $('ps-critical').textContent = ''; return; }
        const d = r.data, esc = IIPL.escapeHtml;
        set('ps-dep-sub', `${d.approvedDependencies} approved · ${d.blockingDependencies} blocking · ${d.proposedDependencies} awaiting approval`);
        $('ps-bottlenecks').innerHTML = d.bottlenecks.length === 0
            ? '<span class="faint">No blocked or overdue item is holding up other work.</span>'
            : d.bottlenecks.map(x => `<div class="mb-2"><a href="/Projects/${x.projectId}/Dependencies"><span class="code">${esc(x.projectCode)}</span> ${esc(x.bottleneck.label)}</a>
                <span class="pill pill-danger no-dot">${esc(x.bottleneck.reason)}</span>
                <div class="faint">${x.bottleneck.owners.length ? esc(x.bottleneck.owners.join(', ')) : 'nobody assigned'} · chain: ${esc(x.bottleneck.chain.slice(0, 4).join(' → '))}${x.bottleneck.chain.length > 4 ? ' …' : ''}</div></div>`).join('');
        $('ps-critical').innerHTML = d.criticalEmployees.length === 0
            ? '<span class="faint">No employee is critical to other work yet.</span>'
            : d.criticalEmployees.map(x => `<div class="mb-2"><strong>${esc(x.name)}</strong> <span class="pill pill-warning no-dot">score ${x.score}</span>
                <div class="faint">${esc(x.reasons.join('; '))}</div></div>`).join('');
    }

    load();
    loadDependencies();
    $('refresh')?.addEventListener('click', () => { load(); loadDependencies(); });
})();
