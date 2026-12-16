// Record leave on an employee's behalf: live day count from the server for the chosen employee.
(function () {
    'use strict';
    const form = document.getElementById('record-form');
    if (!form) { return; }
    const { api, escapeHtml } = window.IIPL;
    const $ = id => document.getElementById(id);
    const out = $('record-total');
    let timer = null, seq = 0;

    function syncSessions() {
        const half = ($('leaveTypeId').selectedOptions[0] || {}).dataset?.half === '1';
        const single = $('startDate').value && $('startDate').value === $('endDate').value;
        ['startSession', 'endSession'].forEach(id => {
            const el = $(id);
            el.disabled = !half || (id === 'endSession' && single);
            if (el.disabled) { el.value = 'FullDay'; }
        });
    }

    async function preview() {
        const emp = $('employeeId').value, type = $('leaveTypeId').value, start = $('startDate').value;
        let end = $('endDate').value;
        if (start && (!end || end < start)) { end = start; $('endDate').value = start; }
        syncSessions();
        if (!emp || !type || !start) {
            out.innerHTML = '<span class="faint small">Choose an employee, a leave type and dates to see the leave days.</span>';
            return;
        }
        const n = ++seq;
        const single = start === end;
        const r = await api('/web-api/leave/preview-for/' + encodeURIComponent(emp), {
            method: 'POST',
            body: {
                leaveTypeId: Number(type), startDate: start, startSession: $('startSession').value,
                endDate: end, endSession: single ? $('startSession').value : $('endSession').value, reason: 'Preview',
            },
        });
        if (n !== seq) { return; }
        if (!r.ok) {
            out.innerHTML = '<span class="text-danger small">' + escapeHtml(r.error || 'These dates cannot be recorded.') + '</span>';
            return;
        }
        const p = r.data;
        let text = Number(p.chargeableDays) + ' leave day(s) of ' + p.calendarDays + ' calendar day(s).';
        text += p.tracksBalance ? ' Balance ' + Number(p.remainingBefore) + ' → ' + Number(p.remainingAfter) + '.' : ' Does not use a balance.';
        if (p.attachmentRequired) { text += ' A supporting document is required.'; }
        text += ' Approver: ' + (p.routeTier === 'Escalated' ? 'Super Admin' : 'HR') + '.';
        out.innerHTML = '<strong>' + escapeHtml(String(Number(p.chargeableDays))) + '</strong> <span class="small">' + escapeHtml(text) + '</span>';
    }

    function schedule() { clearTimeout(timer); timer = setTimeout(preview, 250); }
    ['employeeId', 'leaveTypeId', 'startDate', 'endDate', 'startSession', 'endSession'].forEach(id => $(id).addEventListener('change', schedule));
    form.addEventListener('submit', () => {
        // Disabled selects are not posted; send the full-day value explicitly.
        ['startSession', 'endSession'].forEach(id => { $(id).disabled = false; });
        if ($('startDate').value === $('endDate').value) { $('endSession').value = $('startSession').value; }
    });
    syncSessions();
    preview();
})();
