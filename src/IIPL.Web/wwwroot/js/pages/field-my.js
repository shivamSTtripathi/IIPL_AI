// Field visit actions for the assigned employee.
(function () {
    'use strict';
    const root = document.getElementById('field-my');
    if (!root) { return; }
    const { api, toast } = window.IIPL;
    const modalEl = document.getElementById('notes-modal');
    const modal = new bootstrap.Modal(modalEl);

    function askText(title, label, required) {
        return new Promise(resolve => {
            document.getElementById('notes-title').textContent = title;
            document.getElementById('notes-label').textContent = label;
            const text = document.getElementById('notes-text');
            text.value = '';
            let done = false;
            const ok = document.getElementById('notes-ok');
            const onOk = () => {
                if (required && !text.value.trim()) { text.classList.add('input-validation-error'); return; }
                done = true; modal.hide(); resolve(text.value.trim());
            };
            ok.onclick = onOk;
            modalEl.addEventListener('hidden.bs.modal', () => { if (!done) { resolve(null); } }, { once: true });
            modal.show();
            setTimeout(() => text.focus(), 300);
        });
    }

    root.addEventListener('click', async e => {
        const btn = e.target.closest('button[data-act]');
        if (!btn) { return; }
        const id = btn.dataset.id;
        const act = btn.dataset.act;
        let r;
        if (act === 'accept') {
            btn.disabled = true;
            r = await api('/web-api/field/' + id + '/accept', { method: 'POST' });
        } else if (act === 'decline') {
            const reason = await askText('Decline assignment', 'Why can you not take this visit?', true);
            if (reason === null) { return; }
            btn.disabled = true;
            r = await api('/web-api/field/' + id + '/decline', { method: 'POST', body: { reason } });
        } else {
            let notes = null;
            if (act === 'check-out') {
                notes = await askText('Finish visit', 'Visit outcome (optional)', false);
                if (notes === null) { return; }
            }
            btn.disabled = true;
            const original = btn.innerHTML;
            btn.innerHTML = '<span class="spinner-inline"></span> Locating…';
            const pos = await IIPL.getPosition();
            if (pos.error) { toast(pos.error, 'error'); }
            r = await api('/web-api/field/' + id + '/' + act, {
                method: 'POST',
                body: {
                    latitude: pos.error ? null : pos.latitude, longitude: pos.error ? null : pos.longitude, accuracyMeters: pos.error ? null : pos.accuracy,
                    clientTimeUtc: new Date().toISOString(), deviceRef: IIPL.deviceRef(), notes
                }
            });
            btn.innerHTML = original;
        }
        if (r.ok) {
            toast({ accept: 'Assignment accepted.', decline: 'Assignment declined.', 'check-in': 'Checked in at the destination.', 'check-out': 'Visit completed and sent for review.' }[act], 'success');
            setTimeout(() => location.reload(), 700);
        } else {
            btn.disabled = false;
            toast(r.error, 'error');
        }
    });
})();
