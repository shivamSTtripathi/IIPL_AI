// Notifications bell in the top bar: unread count (refreshed every minute) and the latest items when opened.
(function () {
    'use strict';
    const bell = document.getElementById('notify-bell');
    if (!bell || !window.IIPL) { return; }
    const { api, escapeHtml, icons } = window.IIPL;
    const count = document.getElementById('notify-count');
    const items = document.getElementById('notify-items');
    const ICON = { Birthday: 'cake', Holiday: 'party-popper', Leave: 'calendar-check' };
    const when = new Intl.DateTimeFormat('en-IN', { timeZone: 'Asia/Kolkata', day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' });

    function setCount(n) {
        const v = Math.max(0, Number(n) || 0);
        count.textContent = v > 99 ? '99+' : String(v);
        count.classList.toggle('d-none', v === 0);
        bell.querySelector('button').setAttribute('aria-label', v ? 'Notifications, ' + v + ' unread' : 'Notifications');
    }

    async function refreshCount() {
        const r = await api('/web-api/notifications/unread-count');
        if (r.ok) { setCount(r.data); }
    }

    function render(list) {
        if (!list.length) {
            items.innerHTML = '<div class="faint small p-3">No notifications yet.</div>';
            return;
        }
        items.innerHTML = list.map(n =>
            '<button type="button" class="notify-item' + (n.isRead ? '' : ' unread') + '" data-id="' + escapeHtml(String(n.id)) + '" data-link="' + escapeHtml(n.linkUrl || '') + '">' +
            '<i data-lucide="' + (ICON[n.category] || 'bell') + '"></i>' +
            '<span class="flex-grow-1"><span class="d-block fw-semibold">' + escapeHtml(n.title) + '</span>' +
            '<span class="d-block small muted">' + escapeHtml(n.body) + '</span>' +
            '<span class="d-block faint small">' + escapeHtml(when.format(new Date(n.createdAtUtc.endsWith('Z') ? n.createdAtUtc : n.createdAtUtc + 'Z'))) + '</span></span></button>').join('');
        icons();
    }

    async function load() {
        const r = await api('/web-api/notifications?take=10');
        if (r.ok && Array.isArray(r.data)) { render(r.data); }
        else { items.innerHTML = '<div class="faint small p-3">Notifications could not be loaded.</div>'; }
    }

    bell.addEventListener('show.bs.dropdown', load);
    items.addEventListener('click', async e => {
        const item = e.target.closest('.notify-item');
        if (!item) { return; }
        await api('/web-api/notifications/' + encodeURIComponent(item.dataset.id) + '/read', { method: 'POST' });
        const link = item.dataset.link;
        // Only follow links inside this site.
        if (link && link.startsWith('/') && !link.startsWith('//')) { window.location.href = link; return; }
        item.classList.remove('unread');
        refreshCount();
    });
    document.getElementById('notify-read-all').addEventListener('click', async () => {
        await api('/web-api/notifications/read-all', { method: 'POST' });
        items.querySelectorAll('.notify-item.unread').forEach(x => x.classList.remove('unread'));
        setCount(0);
    });

    refreshCount();
    setInterval(() => { if (!document.hidden) { refreshCount(); } }, 60000);
})();
