// Phase 2 Step 8: interactive dependency graph (ECharts graph series). Data and filters come from /web-api/dependency-graph.
(function () {
    'use strict';
    const $ = id => document.getElementById(id);
    if (!$('graph-page') || typeof echarts === 'undefined') { return; }
    const { api, escapeHtml: esc, cssVar } = window.IIPL;

    const CATEGORIES = ['Project', 'Module', 'Task', 'Employee'];
    const KIND_INDEX = { project: 0, module: 1, task: 2, employee: 3 };
    const params = new URLSearchParams(location.search);
    const state = { data: null, layout: 'hierarchy', collapsed: new Set(), hideTasks: false };
    const chart = echarts.init($('dep-graph'), null, { renderer: 'canvas' });
    window.addEventListener('resize', () => chart.resize());

    const colors = () => ({
        text: cssVar('--text'), text2: cssVar('--text-2'), muted: cssVar('--text-3'), border: cssVar('--border'), surface: cssVar('--surface'),
        accent: cssVar('--accent'), success: cssVar('--success'), warning: cssVar('--warning'), danger: cssVar('--danger'), info: cssVar('--info'),
        surface3: cssVar('--surface-3')
    });

    // ------------------------------------------------------------ data

    async function load() {
        const q = new URLSearchParams();
        ['projectId', 'moduleId', 'employeeId', 'status'].forEach(k => { if (params.get(k)) { q.set(k, params.get(k)); } });
        const r = await api('/web-api/dependency-graph?' + q);
        if (!r.ok) { IIPL.toast(r.error, 'error'); showMessage(r.error); return; }
        state.data = r.data;
        fillFilters(r.data);
        showMessage(r.data.message);
        $('graph-count').textContent = `${r.data.nodes.length} of ${r.data.totalNodes} items · ${r.data.edges.filter(e => e.kind.endsWith('Dependency')).length} dependencies`;
        renderInsights(r.data.insights);
        render();
    }

    function fillFilters(d) {
        const fill = (id, items, label, selected) => {
            const el = $(id);
            el.innerHTML = `<option value="">${label}</option>` + items.map(i => `<option value="${i.id}">${esc(i.name)}</option>`).join('');
            el.value = selected || '';
        };
        fill('g-project', d.projectOptions, 'All projects', params.get('projectId'));
        fill('g-module', d.moduleOptions, 'All modules', params.get('moduleId'));
        fill('g-employee', d.employeeOptions, 'Everyone', params.get('employeeId'));
        $('g-status').value = params.get('status') || '';
    }

    function showMessage(text) {
        $('graph-message').textContent = text || '';
        $('graph-message').classList.toggle('d-none', !text);
    }

    // ------------------------------------------------------------ visibility (expand / collapse)

    function visibleNodes() {
        const d = state.data;
        const byId = new Map(d.nodes.map(n => [n.id, n]));
        const hidden = new Set();
        d.nodes.forEach(n => {
            if (n.kind === 'task' && (state.hideTasks || state.collapsed.has('m:' + n.moduleId) || state.collapsed.has('p:' + n.projectId))) { hidden.add(n.id); }
            if (n.kind === 'module' && state.collapsed.has('p:' + n.projectId)) { hidden.add(n.id); }
        });
        // Employees stay visible while they are attached to something visible.
        d.nodes.filter(n => n.kind === 'employee').forEach(n => {
            const attached = d.edges.some(e => e.source === n.id && byId.has(e.target) && !hidden.has(e.target));
            if (!attached && d.edges.some(e => e.source === n.id)) { hidden.add(n.id); }
        });
        return d.nodes.filter(n => !hidden.has(n.id));
    }

    // ------------------------------------------------------------ layout

    // Each project gets its own horizontal band; inside it columns are the server's longest-path layers, so prerequisites sit left of
    // what depends on them. Employees go in a band underneath, under the middle of the items they work on.
    function hierarchyPositions(nodes) {
        const pos = {};
        const colW = 300, rowH = 56, taskH = 34, bandGap = 80;
        const work = nodes.filter(n => n.kind !== 'employee');
        const projects = [...new Set(work.map(n => n.projectId))].sort((a, b) => a - b);
        let top = 0;
        projects.forEach(pid => {
            // Project and modules on the band's first rows, tasks on the rows under them, both in layer columns.
            const place = (items, startY, h) => {
                const byLayer = new Map();
                items.forEach(n => { if (!byLayer.has(n.layer)) { byLayer.set(n.layer, []); } byLayer.get(n.layer).push(n); });
                let rows = 0;
                byLayer.forEach((list, layer) => {
                    list.sort((a, b) => (KIND_INDEX[a.kind] - KIND_INDEX[b.kind]) || ((a.moduleId || 0) - (b.moduleId || 0)) || a.label.localeCompare(b.label))
                        .forEach((n, i) => { pos[n.id] = [layer * colW, startY + i * h]; });
                    rows = Math.max(rows, list.length);
                });
                return rows;
            };
            const inProject = work.filter(n => n.projectId === pid);
            const headRows = Math.max(1, place(inProject.filter(n => n.kind !== 'task'), top, rowH));
            const taskRows = place(inProject.filter(n => n.kind === 'task'), top + headRows * rowH, taskH);
            top += headRows * rowH + taskRows * taskH + bandGap;
        });
        const attachedX = id => {
            const xs = state.data.edges.filter(e => e.source === id && pos[e.target]).map(e => pos[e.target][0]);
            return xs.length ? xs.reduce((a, b) => a + b, 0) / xs.length : 0;
        };
        const lanes = [];
        nodes.filter(n => n.kind === 'employee').map(n => ({ n, x: attachedX(n.id) })).sort((a, b) => a.x - b.x).forEach(({ n, x }) => {
            let lane = lanes.findIndex(last => x - last >= 150);
            if (lane < 0) { lanes.push(x); lane = lanes.length - 1; } else { lanes[lane] = x; }
            pos[n.id] = [x, top + 20 + lane * rowH];
        });
        return pos;
    }

    // ------------------------------------------------------------ render

    function nodeStyle(n, c) {
        const base = { project: c.accent, module: c.info, task: c.surface3, employee: c.success }[n.kind];
        const style = { color: base, borderColor: c.border, borderWidth: 1 };
        if (n.kind === 'task' && n.status === 'Completed') { style.color = c.success; style.opacity = 0.75; }
        if (n.isBlocked || n.isOverdue) { style.borderColor = c.danger; style.borderWidth = 3; }
        if (n.kind === 'employee' && n.isShared) { style.borderColor = c.info; style.borderWidth = 3; }
        if (n.kind === 'employee' && n.isCritical) { style.shadowBlur = 22; style.shadowColor = c.warning; style.borderColor = c.warning; style.borderWidth = 3; }
        if (n.kind === 'employee' && n.needsReassignment) { style.borderColor = c.danger; style.borderType = 'dashed'; style.borderWidth = 3; }
        if (n.kind === 'module' && n.isCritical) { style.shadowBlur = 10; style.shadowColor = c.danger; }
        return style;
    }

    function edgeStyle(e, c) {
        switch (e.kind) {
            case 'contains': return { color: c.border, width: 1, opacity: 0.7 };
            case 'assigned': return { color: c.success, width: 1, type: 'dotted', opacity: 0.55 };
            default: {
                if (e.isDelayedChain) { return { color: c.danger, width: 3, type: 'dashed', curveness: 0.15 }; }
                if (e.isBlocking) { return { color: c.danger, width: 2.5, curveness: 0.15 }; }
                return { color: c.accent, width: 2, curveness: 0.15 };
            }
        }
    }

    function render() {
        const d = state.data, c = colors();
        const dark = document.documentElement.getAttribute('data-bs-theme') !== 'light';
        const nodes = visibleNodes();
        const ids = new Set(nodes.map(n => n.id));
        const pos = state.layout === 'hierarchy' ? hierarchyPositions(nodes) : null;
        // The hierarchy keeps its spacing: the canvas grows with the bands (node sizes are in pixels, so shrinking to fit would overlap them).
        const box = $('dep-graph');
        const ys = pos ? Object.values(pos).map(p => p[1]) : [];
        const wanted = pos && ys.length ? Math.min(1800, Math.max(460, Math.max(...ys) - Math.min(...ys) + 160)) + 'px' : '';
        if (box.style.height !== wanted) { box.style.height = wanted; chart.resize(); }
        const size = { project: 46, module: 34, task: 16, employee: 24 };
        const symbol = { project: 'roundRect', module: 'rect', task: 'circle', employee: 'pin' };

        const seriesNodes = nodes.map(n => ({
            id: n.id, name: n.label, category: KIND_INDEX[n.kind], raw: n,
            x: pos ? pos[n.id][0] : undefined, y: pos ? pos[n.id][1] : undefined,
            symbol: symbol[n.kind], symbolSize: n.kind === 'module' ? (pos ? [170, 34] : [124, 26]) : n.kind === 'project' ? (pos ? [90, 34] : [70, 28]) : size[n.kind],
            itemStyle: nodeStyle(n, c),
            label: {
                show: n.kind !== 'task' || nodes.length < 160,
                position: n.kind === 'task' ? 'right' : n.kind === 'employee' ? 'bottom' : 'inside',
                color: n.kind === 'module' || n.kind === 'project' ? (dark ? '#0b1220' : '#ffffff') : c.text2, fontSize: n.kind === 'task' ? 10 : 11, fontWeight: n.kind === 'task' ? 'normal' : 600,
                formatter: () => (state.collapsed.has(n.id) ? '⊕ ' : '') + truncate(n.kind === 'project' ? n.code : n.label, n.kind === 'task' ? 34 : pos ? 24 : 17)
            }
        }));
        const seriesEdges = d.edges.filter(e => ids.has(e.source) && ids.has(e.target)).map(e => ({
            source: e.source, target: e.target, raw: e, lineStyle: edgeStyle(e, c),
            symbol: e.kind.endsWith('Dependency') ? ['none', 'arrow'] : ['none', 'none'], symbolSize: 9
        }));

        chart.setOption({
            backgroundColor: 'transparent',
            tooltip: { trigger: 'item', confine: true, formatter: tooltip },
            legend: [{ data: CATEGORIES, top: 8, left: 8, textStyle: { color: c.text2 }, itemWidth: 12, itemHeight: 10 }],
            animationDurationUpdate: 400,
            series: [{
                type: 'graph', layout: pos ? 'none' : 'force', roam: true, top: 50, bottom: 40, left: 60, right: 220, draggable: true, scaleLimit: { min: 0.15, max: 4 },
                categories: CATEGORIES.map((name, i) => ({ name, itemStyle: { color: [c.accent, c.info, c.surface3, c.success][i] } })),
                force: { repulsion: 520, edgeLength: [70, 180], gravity: 0.06, layoutAnimation: true },
                emphasis: { focus: 'adjacency', lineStyle: { width: 4 } },
                edgeSymbol: ['none', 'arrow'],
                data: seriesNodes, links: seriesEdges
            }]
        }, true);
    }

    function truncate(s, n) { return s.length > n ? s.slice(0, n - 1) + '…' : s; }

    function tooltip(p) {
        if (p.dataType === 'edge') {
            const e = p.data.raw, nodes = new Map(state.data.nodes.map(n => [n.id, n]));
            const s = nodes.get(e.source), t = nodes.get(e.target);
            if (e.kind === 'contains') { return `${esc(s.label)} contains ${esc(t.label)}`; }
            if (e.kind === 'assigned') { return `${esc(s.label)} works on ${esc(t.label)}${e.isLead ? ' (lead)' : ''}`; }
            return `<strong>${esc(t.label)}</strong> waits for <strong>${esc(s.label)}</strong>` +
                (e.isDelayedChain ? '<br><span style="color:var(--danger)">on a delayed chain</span>' : e.isBlocking ? '<br><span style="color:var(--danger)">blocking: prerequisite not completed</span>' : '');
        }
        const n = p.data.raw;
        const flags = [n.isBlocked ? 'blocked' : null, n.isOverdue ? 'overdue' : null, n.isCritical ? 'critical' : null, n.isShared ? 'on several modules/projects' : null,
            n.needsReassignment ? 'needs reassignment' : null].filter(Boolean);
        return `<strong>${esc(n.label)}</strong><br>${esc(n.kind)}${n.status ? ' · ' + esc(n.status) : ''}${n.progress != null ? ' · ' + n.progress + '%' : ''}` +
            (n.kind === 'employee' ? `<br>${n.projects} project(s) · ${n.modules} module(s) · ${n.openTasks} open task(s) · score ${n.criticalityScore}` : '') +
            (flags.length ? `<br><span style="color:var(--warning)">${esc(flags.join(', '))}</span>` : '');
    }

    // ------------------------------------------------------------ side panel

    function openPanel(n) {
        const d = state.data, nodes = new Map(d.nodes.map(x => [x.id, x]));
        const out = d.edges.filter(e => e.source === n.id), inc = d.edges.filter(e => e.target === n.id);
        const list = (title, items) => items.length ? `<div class="mt-2"><div class="faint">${title}</div>${items.map(i => `<div>${i}</div>`).join('')}</div>` : '';
        const name = id => esc(nodes.get(id)?.label ?? id);
        const flags = [n.isBlocked ? '<span class="pill pill-danger no-dot">Blocked</span>' : '', n.isOverdue ? '<span class="pill pill-danger no-dot">Overdue</span>' : '',
            n.isCritical ? '<span class="pill pill-warning no-dot">Critical</span>' : '', n.isShared ? '<span class="pill pill-accent no-dot">Shared</span>' : '',
            n.needsReassignment ? '<span class="pill pill-danger no-dot">Needs reassignment</span>' : ''].join(' ');
        let html = `<div class="mb-2">${esc(n.status ?? '')}${n.progress != null ? ' · ' + n.progress + '%' : ''} ${flags}</div>`;
        if (n.dueDate) { html += `<div class="faint">Due ${esc(IIPL.shortDate ? IIPL.shortDate(n.dueDate) : n.dueDate)}</div>`; }
        if (n.kind === 'employee') {
            html += `<div>${esc(n.code ?? '')} · ${n.projects} project(s) · ${n.modules} module(s) · ${n.openTasks} open task(s)</div><div>Criticality score <strong>${n.criticalityScore}</strong></div>`;
            html += list('Modules', out.filter(e => nodes.get(e.target)?.kind === 'module').map(e => name(e.target) + (e.isLead ? ' <span class="faint">(lead)</span>' : '')));
            html += list('Tasks', out.filter(e => nodes.get(e.target)?.kind === 'task').map(e => name(e.target) + ` <span class="faint">${esc(nodes.get(e.target).status)}</span>`));
            const crit = d.insights.criticalEmployees.find(x => x.nodeId === n.id);
            if (crit) { html += list('Why critical', crit.reasons.map(esc)); }
            html += `<a class="btn btn-primary btn-sm mt-3" href="/EmployeeWork/Details/${n.entityId}">Employee work monitoring</a>`;
        } else if (n.kind === 'module') {
            html += list('Waits for', inc.filter(e => e.kind === 'moduleDependency').map(e => name(e.source) + (e.isBlocking ? ' <span class="pill pill-danger no-dot">blocking</span>' : '')));
            html += list('Needed by', out.filter(e => e.kind === 'moduleDependency').map(e => name(e.target)));
            html += list('Team', inc.filter(e => e.kind === 'assigned').map(e => name(e.source) + (e.isLead ? ' <span class="faint">(lead)</span>' : '')));
            html += list('Tasks', out.filter(e => e.kind === 'contains').map(e => name(e.target) + ` <span class="faint">${esc(nodes.get(e.target)?.status ?? '')}</span>`));
            html += `<div class="d-flex gap-2 mt-3"><a class="btn btn-primary btn-sm" href="/Projects/${n.projectId}/Modules/${n.entityId}">Module details</a>` +
                `<button class="btn btn-ghost btn-sm" type="button" data-toggle-node="${n.id}">${state.collapsed.has(n.id) ? 'Expand tasks' : 'Collapse tasks'}</button></div>`;
        } else if (n.kind === 'task') {
            html += list('Waits for', inc.filter(e => e.kind === 'taskDependency').map(e => name(e.source) + (e.isBlocking ? ' <span class="pill pill-danger no-dot">blocking</span>' : '')));
            html += list('Needed by', out.filter(e => e.kind === 'taskDependency').map(e => name(e.target)));
            html += list('Assignees', inc.filter(e => e.kind === 'assigned').map(e => name(e.source)));
            html += `<a class="btn btn-primary btn-sm mt-3" href="/Tasks/Details/${n.entityId}">Task details</a>`;
        } else {
            html += list('Modules', out.filter(e => e.kind === 'contains').map(e => name(e.target)));
            html += `<div class="d-flex gap-2 mt-3"><a class="btn btn-primary btn-sm" href="/ProjectMonitoring/Details/${n.entityId}">Project monitoring</a>` +
                `<a class="btn btn-ghost btn-sm" href="/Projects/${n.entityId}/Dependencies">Dependencies</a>` +
                `<button class="btn btn-ghost btn-sm" type="button" data-toggle-node="${n.id}">${state.collapsed.has(n.id) ? 'Expand' : 'Collapse'}</button></div>`;
        }
        $('gp-title').textContent = n.label;
        $('gp-body').innerHTML = html;
        $('graph-panel').classList.remove('d-none');
    }

    function renderInsights(ins) {
        const box = (title, items) => `<div class="col-lg-4"><div class="panel h-100"><div class="panel-head"><h3 class="h6 mb-0">${title}</h3></div>` +
            (items.length ? items.join('') : '<span class="faint small">None.</span>') + '</div></div>';
        $('graph-insights').innerHTML =
            box('Bottlenecks', ins.bottlenecks.map(b => `<div class="small mb-1"><a href="#" data-focus="${b.nodeId}">${esc(b.label)}</a> <span class="faint">${esc(b.reason)}</span></div>`)) +
            box('Critical employees', ins.criticalEmployees.map(e => `<div class="small mb-1"><a href="#" data-focus="${e.nodeId}">${esc(e.name)}</a> <span class="pill pill-warning no-dot">score ${e.score}</span></div>`)) +
            box('Modules depending on one person', ins.singleOwnerModules.map(s => `<div class="small mb-1"><a href="#" data-focus="${s.moduleNodeId}">${esc(s.module)}</a> <span class="faint">only ${esc(s.employee)}</span></div>`));
    }

    function focusNode(id) {
        const n = state.data.nodes.find(x => x.id === id);
        if (!n) { return; }
        if (n.kind === 'task') { state.hideTasks = false; state.collapsed.delete('m:' + n.moduleId); state.collapsed.delete('p:' + n.projectId); render(); }
        chart.dispatchAction({ type: 'highlight', seriesIndex: 0, name: n.label });
        openPanel(n);
    }

    // ------------------------------------------------------------ events

    chart.on('click', p => { if (p.dataType === 'node') { openPanel(p.data.raw); } });
    chart.on('dblclick', p => { if (p.dataType === 'node' && (p.data.raw.kind === 'project' || p.data.raw.kind === 'module')) { toggle(p.data.raw.id); } });

    function toggle(id) {
        if (state.collapsed.has(id)) { state.collapsed.delete(id); } else { state.collapsed.add(id); }
        render();
        const n = state.data.nodes.find(x => x.id === id);
        if (n && !$('graph-panel').classList.contains('d-none')) { openPanel(n); }
    }

    document.addEventListener('click', e => {
        const t = e.target.closest('[data-toggle-node]');
        if (t) { toggle(t.getAttribute('data-toggle-node')); return; }
        const f = e.target.closest('[data-focus]');
        if (f) { e.preventDefault(); focusNode(f.getAttribute('data-focus')); return; }
        const l = e.target.closest('[data-layout]');
        if (l) {
            state.layout = l.getAttribute('data-layout');
            document.querySelectorAll('[data-layout]').forEach(b => b.classList.toggle('active', b === l));
            render();
        }
    });
    $('gp-close').addEventListener('click', () => $('graph-panel').classList.add('d-none'));
    $('g-reset').addEventListener('click', () => { state.collapsed.clear(); render(); });
    $('g-collapse-tasks').addEventListener('click', () => {
        state.hideTasks = !state.hideTasks;
        $('g-collapse-tasks').querySelector('span').textContent = state.hideTasks ? 'Show tasks' : 'Hide tasks';
        render();
    });
    // Keep only the filters that are set, so the URL stays short and shareable.
    $('graph-filters').addEventListener('submit', e => {
        e.preventDefault();
        const q = new URLSearchParams(new FormData(e.target));
        [...q.keys()].forEach(k => { if (!q.get(k)) { q.delete(k); } });
        location.search = q.toString();
    });
    // Re-render with the new palette when the light/dark theme changes.
    new MutationObserver(() => { if (state.data) { render(); } }).observe(document.documentElement, { attributes: true, attributeFilter: ['data-bs-theme'] });

    load();
})();
