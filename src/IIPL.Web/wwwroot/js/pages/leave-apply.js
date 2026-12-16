// "Apply for leave": pick dates on the calendar, see the server-calculated day count live, then submit.
// The server re-checks every rule on submit; nothing here is trusted for the decision.
(function () {
    'use strict';
    const root = document.getElementById('leave-apply');
    if (!root) { return; }
    const { api, icons, toast } = window.IIPL;
    const $ = id => document.getElementById(id);

    const form = $('apply-form'), typeSel = $('leaveTypeId'), startInput = $('startDate'), endInput = $('endDate');
    const startSession = $('startSession'), endSession = $('endSession'), endSessionWrap = $('end-session-wrap');
    const submitBtn = $('apply-submit'), fileInput = $('attachment'), previewError = $('preview-error');
    const joined = root.dataset.joined;
    const maxBytes = Number(root.dataset.maxMb || 5) * 1024 * 1024;
    const allowed = (root.dataset.extensions || '').split(',').map(x => x.trim().toLowerCase()).filter(Boolean);

    const sel = { start: null, end: null, picking: false };
    let previewOk = false, attachmentRequired = false, previewTimer = null, previewSeq = 0;

    // ---- Calendar ----
    const cal = window.IIPL.LeaveCalendar.create({
        root,
        selectable: true,
        decorate(day) {
            const classes = [];
            let label = '';
            if (sel.start && day.date >= sel.start && day.date <= (sel.end || sel.start)) {
                classes.push('in-range');
                if (day.date === sel.start || day.date === sel.end) { classes.push('range-edge'); }
                label = 'selected';
            }
            const fullyBooked = day.leaves.some(l => l.isOwn && !l.half && (l.status === 'Pending' || l.status === 'Approved'));
            const beforeJoining = joined && day.date < joined;
            if (fullyBooked) { label = (label ? label + ', ' : '') + 'you already have leave on this day'; }
            return { classes, blocked: beforeJoining || fullyBooked, label };
        },
        onDayClick(day) {
            if (!sel.picking || !sel.start || day.date < sel.start) {
                sel.start = day.date; sel.end = day.date; sel.picking = true;
            } else {
                sel.end = day.date; sel.picking = false;
            }
            syncInputsFromSelection();
        },
    });

    // ---- Sessions ----
    function allowsHalf() {
        const opt = typeSel.selectedOptions[0];
        return !opt || opt.dataset.half !== '0';
    }

    function setOptions(select, options, keep) {
        const current = keep ? select.value : null;
        select.innerHTML = options.map(o => '<option value="' + o[0] + '">' + o[1] + '</option>').join('');
        select.value = options.some(o => o[0] === current) ? current : options[0][0];
    }

    function refreshSessions() {
        const single = !sel.start || sel.start === sel.end;
        const half = allowsHalf();
        if (single) {
            setOptions(startSession, half ? [['FullDay', 'Full day'], ['FirstHalf', 'First half'], ['SecondHalf', 'Second half']] : [['FullDay', 'Full day']], true);
            endSessionWrap.classList.add('invisible');
        } else {
            setOptions(startSession, half ? [['FullDay', 'Full day'], ['SecondHalf', 'From second half']] : [['FullDay', 'Full day']], true);
            setOptions(endSession, half ? [['FullDay', 'Full day'], ['FirstHalf', 'Until first half']] : [['FullDay', 'Full day']], true);
            endSessionWrap.classList.remove('invisible');
        }
    }

    function currentSessions() {
        const single = sel.start && sel.start === sel.end;
        return { start: startSession.value || 'FullDay', end: single ? (startSession.value || 'FullDay') : (endSession.value || 'FullDay') };
    }

    // ---- Selection <-> inputs ----
    function syncInputsFromSelection() {
        startInput.value = sel.start || '';
        endInput.value = sel.end || '';
        refreshSessions();
        cal.render();
        $('cal-hint').textContent = sel.picking
            ? 'Now click the last day of your leave, or the same day again for a single day.'
            : 'Click a day to start a new selection.';
        schedulePreview();
    }

    function syncSelectionFromInputs() {
        sel.start = startInput.value || null;
        sel.end = endInput.value || sel.start;
        if (sel.start && sel.end && sel.end < sel.start) { sel.end = sel.start; endInput.value = sel.start; }
        if (sel.start && !endInput.value) { endInput.value = sel.start; }
        sel.picking = false;
        refreshSessions();
        if (sel.start) {
            const y = Number(sel.start.slice(0, 4)), m = Number(sel.start.slice(5, 7));
            if (y !== cal.state.year || m !== cal.state.month) { cal.load(y, m); } else { cal.render(); }
        } else {
            cal.render();
        }
        schedulePreview();
    }

    startInput.addEventListener('change', syncSelectionFromInputs);
    endInput.addEventListener('change', syncSelectionFromInputs);
    typeSel.addEventListener('change', () => { refreshSessions(); schedulePreview(); });
    startSession.addEventListener('change', schedulePreview);
    endSession.addEventListener('change', schedulePreview);
    $('reason').addEventListener('input', updateSubmitState);

    // ---- Live preview from the server ----
    function showError(msg) {
        previewError.querySelector('div').textContent = msg;
        previewError.classList.toggle('d-none', !msg);
    }

    function resetPreview(text) {
        $('total-days').textContent = '0';
        $('total-detail').textContent = text;
        previewOk = false;
        attachmentRequired = false;
        $('attach-required').classList.add('d-none');
        updateSubmitState();
    }

    function schedulePreview() {
        clearTimeout(previewTimer);
        previewTimer = setTimeout(preview, 250);
    }

    async function preview() {
        showError('');
        if (!typeSel.value || !sel.start) {
            resetPreview(!typeSel.value ? 'Choose a leave type and your dates to see the number of leave days.' : 'Select your dates to see the number of leave days.');
            return;
        }
        const s = currentSessions();
        const seq = ++previewSeq;
        const r = await api('/web-api/leave/preview', {
            method: 'POST',
            body: { leaveTypeId: Number(typeSel.value), startDate: sel.start, startSession: s.start, endDate: sel.end, endSession: s.end, reason: $('reason').value.trim() || 'Preview' },
        });
        if (seq !== previewSeq) { return; }
        if (!r.ok) {
            resetPreview('These dates cannot be applied for.');
            showError(r.error);
            return;
        }
        const p = r.data;
        const offDates = new Set(), holidayDates = new Set();
        p.slots.forEach(x => {
            if (x.reason === 'WeeklyOff') { offDates.add(x.date); }
            if (x.reason === 'Holiday') { holidayDates.add(x.date); }
        });
        $('total-days').textContent = Number(p.chargeableDays).toString();
        const parts = [p.calendarDays + ' calendar day(s)'];
        if (offDates.size) { parts.push(offDates.size + ' weekly off' + (offDates.size > 1 ? 's' : '') + ' not counted'); }
        if (holidayDates.size) { parts.push(holidayDates.size + ' holiday' + (holidayDates.size > 1 ? 's' : '') + ' not counted'); }
        let detail = parts.join(' · ') + '.';
        if (p.tracksBalance) {
            detail += ' Balance: ' + Number(p.remainingBefore) + ' → ' + Number(p.remainingAfter) + ' day(s).';
        } else {
            detail += ' This leave does not use your balance.';
        }
        detail += ' Goes to ' + (p.routeTier === 'Escalated' ? 'the Super Admin' : 'HR') + ' for approval.';
        $('total-detail').textContent = detail;
        attachmentRequired = !!p.attachmentRequired;
        $('attach-required').classList.toggle('d-none', !attachmentRequired);
        previewOk = true;
        const opt = typeSel.selectedOptions[0];
        if (p.tracksBalance && Number(p.remainingAfter) < 0 && !(opt && opt.dataset.negative === '1')) {
            showError('You do not have enough balance for this leave. You can choose fewer days or another leave type.');
            previewOk = false;
        }
        updateSubmitState();
    }

    function updateSubmitState() {
        submitBtn.disabled = !(previewOk && typeSel.value && sel.start && $('reason').value.trim().length > 0);
    }

    // ---- Attachment checks (the server checks again, including the real file type) ----
    function fileProblem() {
        const f = fileInput.files && fileInput.files[0];
        if (!f) { return attachmentRequired ? 'Please attach a supporting document for this leave.' : null; }
        const ext = f.name.includes('.') ? '.' + f.name.split('.').pop().toLowerCase() : '';
        if (allowed.length && !allowed.includes(ext)) { return 'This file type is not allowed. Allowed: ' + allowed.join(', ') + '.'; }
        if (f.size > maxBytes) { return 'The file is larger than ' + root.dataset.maxMb + ' MB.'; }
        if (f.size === 0) { return 'The file is empty.'; }
        return null;
    }

    // ---- Submit ----
    form.addEventListener('submit', async e => {
        e.preventDefault();
        const problem = fileProblem();
        if (problem) { showError(problem); return; }
        showError('');
        submitBtn.disabled = true;
        const s = currentSessions();
        const data = new FormData(form);
        data.set('StartDate', sel.start);
        data.set('EndDate', sel.end);
        data.set('StartSession', s.start);
        data.set('EndSession', s.end);
        if (!(fileInput.files && fileInput.files[0])) { data.delete('Attachment'); }
        const token = document.querySelector('#af-token input[name="__RequestVerificationToken"]');
        let res, body = null;
        try {
            res = await fetch('/web-api/leave/apply', {
                method: 'POST', body: data, credentials: 'same-origin',
                headers: { 'Accept': 'application/json', 'RequestVerificationToken': token ? token.value : '' },
            });
            const text = await res.text();
            if (text) { try { body = JSON.parse(text); } catch (err) { body = null; } }
        } catch (err) {
            showError('Network error. Check your connection and try again.');
            updateSubmitState();
            return;
        }
        if (!res.ok) {
            let msg = (body && (body.title || body.detail)) || 'The application could not be submitted (' + res.status + ').';
            if (body && body.errors) { const all = Object.values(body.errors).flat(); if (all.length) { msg = all.join(' '); } }
            if (res.status === 413) { msg = 'The file is too large.'; }
            showError(msg);
            updateSubmitState();
            return;
        }
        form.classList.add('d-none');
        $('apply-done').classList.remove('d-none');
        $('done-number').textContent = body.applicationNumber;
        $('done-detail').textContent = Number(body.chargeableDays) + ' day(s) · status Pending · sent to '
            + (body.routeTier === 'Escalated' ? 'the Super Admin' : 'HR') + ' for approval.';
        $('done-link').href = '/Leave/Details/' + encodeURIComponent(body.id);
        toast('Leave application ' + body.applicationNumber + ' submitted.', 'success');
        icons();
        cal.load();
    });

    function resetAll() {
        form.reset();
        sel.start = null; sel.end = null; sel.picking = false;
        showError('');
        syncInputsFromSelection();
        resetPreview('Select your dates to see the number of leave days.');
    }

    $('apply-reset').addEventListener('click', e => { e.preventDefault(); resetAll(); });
    $('apply-another').addEventListener('click', () => {
        $('apply-done').classList.add('d-none');
        form.classList.remove('d-none');
        resetAll();
    });

    // ---- Start ----
    refreshSessions();
    const pre = root.dataset.preselect;
    if (pre) {
        sel.start = pre; sel.end = pre;
        startInput.value = pre; endInput.value = pre;
        refreshSessions();
        cal.load(Number(pre.slice(0, 4)), Number(pre.slice(5, 7)));
    } else {
        cal.load();
    }
})();
