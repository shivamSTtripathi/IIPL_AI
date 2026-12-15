// Communication Monitoring UI controller: dashboard KPIs, audited inspections, search, report review & exports.
(function () {
    'use strict';

    const root = document.getElementById('comm-mon-app');
    if (!root || !window.IIPL) { return; }

    const { api, toast, icons, escapeHtml, time, shortDate } = window.IIPL;
    const canView = root.dataset.canView === 'true';
    const canAtt = root.dataset.canAtt === 'true';
    const canAudit = root.dataset.canAudit === 'true';

    let activeTab = canView ? 'convs' : 'audit';
    let reviewingReportId = null;

    const inspectModal = new bootstrap.Modal(document.getElementById('modal-inspect'));
    const reviewModal = new bootstrap.Modal(document.getElementById('modal-review-rep'));

    function fmtIst(utc) {
        if (!utc) { return '—'; }
        return shortDate(new Date(utc)) + ', ' + time(utc);
    }

    function filterQueryString() {
        const p = new URLSearchParams();
        const search = document.getElementById('mf-search')?.value.trim();
        const dept = document.getElementById('mf-dept')?.value;
        const emp = document.getElementById('mf-emp')?.value;
        const type = document.getElementById('mf-type')?.value;
        const from = document.getElementById('mf-from')?.value;
        const to = document.getElementById('mf-to')?.value;
        const flagged = document.getElementById('mf-flagged')?.checked;
        if (search) { p.set('search', search); }
        if (dept) { p.set('departmentId', dept); }
        if (emp) { p.set('employeeId', emp); }
        if (type) { p.set('type', type); }
        if (from) { p.set('from', from); }
        if (to) { p.set('to', to); }
        if (flagged) { p.set('flaggedOnly', 'true'); }
        return p.toString();
    }

    function updateExportLinks() {
        const qs = filterQueryString();
        const xlsx = document.getElementById('btn-export-xlsx');
        const csv = document.getElementById('btn-export-csv');
        if (xlsx) { xlsx.href = '/web-api/teams-monitoring/export?' + qs + (qs ? '&' : '') + 'format=xlsx'; }
        if (csv) { csv.href = '/web-api/teams-monitoring/export?' + qs + (qs ? '&' : '') + 'format=csv'; }
    }

    async function loadDashboard() {
        if (!canView) { return; }
        const res = await api('/web-api/teams-monitoring/dashboard');
        if (!res.ok) { return; }
        const d = res.data;
        document.getElementById('m-total-conv').textContent = d.totalConversations;
        document.getElementById('m-total-msg').textContent = d.totalMessages;
        document.getElementById('m-active-conv').textContent = d.activeConversations;
        document.getElementById('m-group-conv').textContent = d.groupConversations;
        document.getElementById('m-total-att').textContent = d.totalSharedAttachments;
        document.getElementById('m-open-rep').textContent = d.openReportedMessages;

        const deptBody = document.getElementById('mon-dept-body');
        if (deptBody) {
            deptBody.innerHTML = (d.byDepartment || []).map(x =>
                '<tr><td><strong>' + escapeHtml(x.departmentName) + '</strong></td><td>' + x.conversationCount + '</td><td>' + x.messageCount + '</td></tr>'
            ).join('') || '<tr><td colspan="3" class="faint">No department communication data yet.</td></tr>';
        }
    }

    async function loadConversations() {
        if (!canView) { return; }
        updateExportLinks();
        const body = document.getElementById('mon-conv-body');
        const res = await api('/web-api/teams-monitoring/conversations?' + filterQueryString());
        if (!res.ok) {
            body.innerHTML = '<tr><td colspan="9" class="text-danger">' + escapeHtml(res.error || 'Failed to load.') + '</td></tr>';
            return;
        }
        const items = res.data.items || [];
        body.innerHTML = items.length === 0
            ? '<tr><td colspan="9" class="faint">No conversations match these filters.</td></tr>'
            : items.map(c =>
                '<tr>' +
                    '<td><strong>' + escapeHtml(c.title) + '</strong></td>' +
                    '<td><span class="pill ' + (c.type === 'Group' ? 'pill-info' : 'pill-muted') + '">' + escapeHtml(c.type) + '</span></td>' +
                    '<td class="small">' + escapeHtml((c.participantNames || []).join(', ')) + '</td>' +
                    '<td class="small muted">' + escapeHtml((c.departmentNames || []).join(', ') || '—') + '</td>' +
                    '<td>' + c.messageCount + '</td>' +
                    '<td>' + c.attachmentCount + '</td>' +
                    '<td>' + (c.openReportsCount > 0 ? '<span class="pill pill-warning">' + c.openReportsCount + '</span>' : '0') + '</td>' +
                    '<td class="nowrap small">' + escapeHtml(fmtIst(c.lastMessageAtUtc)) + '</td>' +
                    '<td><button type="button" class="btn btn-ghost btn-sm" data-inspect="' + c.id + '"><i data-lucide="eye"></i> Inspect</button></td>' +
                '</tr>'
            ).join('');
        icons();
    }

    async function searchMessages() {
        const body = document.getElementById('mon-msg-body');
        body.innerHTML = '<tr><td colspan="5" class="faint">Searching…</td></tr>';
        const res = await api('/web-api/teams-monitoring/search?' + filterQueryString());
        if (!res.ok) {
            body.innerHTML = '<tr><td colspan="5" class="text-danger">' + escapeHtml(res.error || 'Search failed.') + '</td></tr>';
            return;
        }
        const items = res.data.items || [];
        body.innerHTML = items.length === 0
            ? '<tr><td colspan="5" class="faint">No matching messages found.</td></tr>'
            : items.map(m =>
                '<tr>' +
                    '<td class="nowrap small">' + escapeHtml(fmtIst(m.createdAtUtc)) + '</td>' +
                    '<td>' + escapeHtml(m.conversationTitle) + '</td>' +
                    '<td>' + escapeHtml(m.senderName) + '</td>' +
                    '<td>' + escapeHtml(m.body) + '</td>' +
                    '<td><button type="button" class="btn btn-ghost btn-sm" data-inspect="' + m.conversationId + '">Inspect</button></td>' +
                '</tr>'
            ).join('');
    }

    async function loadReports() {
        const body = document.getElementById('mon-rep-body');
        const st = document.getElementById('rep-status')?.value || '';
        const res = await api('/web-api/teams-monitoring/reports' + (st ? '?status=' + encodeURIComponent(st) : ''));
        if (!res.ok) {
            body.innerHTML = '<tr><td colspan="8" class="text-danger">' + escapeHtml(res.error || 'Failed to load reports.') + '</td></tr>';
            return;
        }
        const items = res.data.items || [];
        body.innerHTML = items.length === 0
            ? '<tr><td colspan="8" class="faint">No reported messages in this view.</td></tr>'
            : items.map(r =>
                '<tr>' +
                    '<td class="nowrap small">' + escapeHtml(fmtIst(r.createdAtUtc)) + '</td>' +
                    '<td>' + escapeHtml(r.conversationTitle) + '</td>' +
                    '<td>' + escapeHtml(r.senderName) + '</td>' +
                    '<td class="small">' + escapeHtml(r.messageBody) + '</td>' +
                    '<td>' + escapeHtml(r.reportedByName) + '</td>' +
                    '<td class="small">' + escapeHtml(r.reason) + '</td>' +
                    '<td><span class="pill ' + (r.status === 'Open' ? 'pill-warning' : r.status === 'Reviewed' ? 'pill-success' : 'pill-muted') + '">' + escapeHtml(r.status) + '</span></td>' +
                    '<td class="nowrap">' +
                        '<button type="button" class="btn btn-ghost btn-sm me-1" data-inspect="' + r.conversationId + '">Inspect</button>' +
                        (r.status === 'Open' ? '<button type="button" class="btn btn-primary btn-sm" data-review-rep="' + r.id + '">Review</button>' : '') +
                    '</td>' +
                '</tr>'
            ).join('');
    }

    async function loadAuditLogs() {
        if (!canAudit) { return; }
        const body = document.getElementById('mon-audit-body');
        const p = new URLSearchParams();
        const actor = document.getElementById('af-actor')?.value.trim();
        const act = document.getElementById('af-action')?.value.trim();
        if (actor) { p.set('actorUserName', actor); }
        if (act) { p.set('action', act); }
        const res = await api('/web-api/teams-monitoring/audit-logs?' + p.toString());
        if (!res.ok) {
            body.innerHTML = '<tr><td colspan="8" class="text-danger">' + escapeHtml(res.error || 'Could not load audit log.') + '</td></tr>';
            return;
        }
        const items = res.data.items || [];
        body.innerHTML = items.length === 0
            ? '<tr><td colspan="8" class="faint">No communication monitoring audit records yet.</td></tr>'
            : items.map(a =>
                '<tr>' +
                    '<td class="nowrap small">' + escapeHtml(fmtIst(a.occurredAtUtc)) + '</td>' +
                    '<td>' + escapeHtml(a.actorUserName) + '</td>' +
                    '<td><span class="code">' + escapeHtml(a.action) + '</span></td>' +
                    '<td>' + (a.targetConversationId ?? '—') + '</td>' +
                    '<td>' + (a.targetMessageId ?? '—') + '</td>' +
                    '<td>' + (a.targetAttachmentId ?? '—') + '</td>' +
                    '<td><pre class="json">' + escapeHtml(a.detailsJson || '') + '</pre></td>' +
                    '<td class="small muted">' + escapeHtml(a.ipAddress || '—') + '</td>' +
                '</tr>'
            ).join('');
    }

    async function inspectConversation(convId) {
        const p = new URLSearchParams();
        const from = document.getElementById('mf-from')?.value;
        const to = document.getElementById('mf-to')?.value;
        const search = document.getElementById('mf-search')?.value.trim();
        if (from) { p.set('from', from); }
        if (to) { p.set('to', to); }
        if (search) { p.set('search', search); }

        const res = await api('/web-api/teams-monitoring/conversations/' + convId + '/inspect?' + p.toString());
        if (!res.ok) { toast(res.error || 'Could not inspect conversation.', 'error'); return; }
        const d = res.data;
        document.getElementById('insp-title').textContent = d.conversation.title + ' (' + d.conversation.type + ')';
        document.getElementById('insp-sub').textContent = 'Participants: ' + (d.conversation.participantNames || []).join(', ');

        const msgsHtml = (d.messages || []).map(m => {
            const attHtml = (m.attachments || []).map(a =>
                canAtt
                    ? '<div class="mt-1"><a class="btn btn-ghost btn-sm" href="/web-api/teams-monitoring/attachments/' + a.id + '"><i data-lucide="download"></i> ' + escapeHtml(a.originalFileName) + '</a></div>'
                    : '<div class="faint small mt-1"><i data-lucide="lock"></i> Attachment: ' + escapeHtml(a.originalFileName) + ' (ViewConversationAttachments permission required)</div>'
            ).join('');
            return '<div class="p-2 mb-2 rounded border bg-body-tertiary">' +
                '<div class="d-flex justify-content-between small"><strong class="' + (m.isFlagged ? 'text-warning' : '') + '">' + escapeHtml(m.senderName) + ' (' + escapeHtml(m.senderCode) + ')</strong><span class="faint">' + escapeHtml(fmtIst(m.createdAtUtc)) + (m.isFlagged ? ' · FLAGGED' : '') + '</span></div>' +
                '<div class="mt-1">' + escapeHtml(m.body) + '</div>' +
                attHtml +
            '</div>';
        }).join('') || '<div class="faint">No messages in the selected filter range.</div>';

        document.getElementById('insp-body').innerHTML = msgsHtml;
        icons();
        inspectModal.show();
    }

    function switchTab(tab) {
        activeTab = tab;
        document.querySelectorAll('#mon-tabs .nav-link').forEach(b => b.classList.toggle('active', b.dataset.tab === tab));
        ['convs', 'messages', 'reports', 'depts', 'audit'].forEach(t => {
            const panel = document.getElementById('tab-' + t);
            if (panel) { panel.classList.toggle('d-none', t !== tab); }
        });
        if (tab === 'convs') { loadConversations(); }
        if (tab === 'messages') { searchMessages(); }
        if (tab === 'reports') { loadReports(); }
        if (tab === 'audit') { loadAuditLogs(); }
    }

    document.getElementById('mon-tabs')?.addEventListener('click', e => {
        const btn = e.target.closest('[data-tab]');
        if (btn) { switchTab(btn.dataset.tab); }
    });

    document.getElementById('btn-mf-apply')?.addEventListener('click', () => {
        if (activeTab === 'messages') { searchMessages(); } else { loadConversations(); }
    });

    document.getElementById('rep-status')?.addEventListener('change', loadReports);
    document.getElementById('btn-audit-refresh')?.addEventListener('click', loadAuditLogs);

    root.addEventListener('click', e => {
        const insp = e.target.closest('[data-inspect]');
        if (insp) { inspectConversation(Number(insp.dataset.inspect)); return; }
        const rev = e.target.closest('[data-review-rep]');
        if (rev) {
            reviewingReportId = Number(rev.dataset.reviewRep);
            document.getElementById('rev-notes').value = '';
            reviewModal.show();
        }
    });

    document.getElementById('btn-save-review')?.addEventListener('click', async () => {
        if (!reviewingReportId) { return; }
        const status = document.getElementById('rev-status').value;
        const reviewNotes = document.getElementById('rev-notes').value;
        const res = await api('/web-api/teams-monitoring/reports/' + reviewingReportId + '/review', {
            method: 'POST', body: { status, reviewNotes },
        });
        if (!res.ok) { toast(res.error || 'Could not save review.', 'error'); return; }
        reviewModal.hide();
        toast('Report decision saved and audited.', 'success');
        loadReports();
        loadDashboard();
    });

    loadDashboard();
    if (canView) { loadConversations(); } else if (canAudit) { loadAuditLogs(); }
})();
