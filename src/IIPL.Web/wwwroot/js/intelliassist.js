// IIPL IntelliAssist – Floating AI Workplace Assistant UI controller.
(function () {
    'use strict';

    const root = document.getElementById('ia-root');
    if (!root || !window.IIPL) { return; }

    const { api, escapeHtml, icons } = window.IIPL;
    const launcher = document.getElementById('ia-launcher');
    const win = document.getElementById('ia-window');
    const welcome = document.getElementById('ia-welcome');
    const messagesBox = document.getElementById('ia-messages');
    const thread = document.getElementById('ia-thread');
    const typingEl = document.getElementById('ia-typing');
    const form = document.getElementById('ia-form');
    const input = document.getElementById('ia-input');
    const sendBtn = document.getElementById('ia-send');
    const sendIcon = document.getElementById('ia-send-icon');
    const sendSpinner = document.getElementById('ia-send-spinner');
    const clearBtn = document.getElementById('ia-clear');
    const minBtn = document.getElementById('ia-minimize');
    const closeBtn = document.getElementById('ia-close');
    const togglePromptsBtn = document.getElementById('ia-toggle-prompts');
    const quickDrawer = document.getElementById('ia-quick-drawer');
    const quickCloseBtn = document.getElementById('ia-quick-close');

    const userKey = root.dataset.userKey || '0';
    const roleLabel = root.dataset.roleLabel || 'Employee';
    const endpoint = root.dataset.endpoint || '/web-api/assistant/message';
    const storageKey = 'iipl-ia-chat-' + userKey;
    const openStateKey = 'iipl-ia-open-' + userKey;
    const istFmt = new Intl.DateTimeFormat('en-IN', {
        timeZone: 'Asia/Kolkata',
        hour: '2-digit',
        minute: '2-digit',
        hour12: true
    });

    let isOpen = false;
    let isBusy = false;
    let lastSentText = '';
    let lastSentAt = 0;
    let state = loadState();

    function loadState() {
        try {
            const raw = sessionStorage.getItem(storageKey);
            if (!raw) { return { conversationId: null, messages: [] }; }
            const parsed = JSON.parse(raw);
            if (parsed && Array.isArray(parsed.messages)) {
                return { conversationId: parsed.conversationId || null, messages: parsed.messages.slice(-40) };
            }
        } catch (e) { /* ignore storage errors */ }
        return { conversationId: null, messages: [] };
    }

    function saveState() {
        try {
            sessionStorage.setItem(storageKey, JSON.stringify({
                conversationId: state.conversationId,
                messages: state.messages.slice(-40)
            }));
        } catch (e) { /* ignore storage errors */ }
    }

    function formatTimeIst(isoUtc) {
        const d = isoUtc ? new Date(isoUtc) : new Date();
        if (Number.isNaN(d.getTime())) { return ''; }
        return istFmt.format(d).toUpperCase() + ' IST';
    }

    function formatInline(escaped) {
        return escaped
            .replace(/`([^`]+)`/g, '<code>$1</code>')
            .replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>');
    }

    function isTableLine(line) {
        const t = line.trim();
        return t.startsWith('|') && t.endsWith('|') && t.length > 2;
    }

    function isSeparatorLine(line) {
        const t = line.trim();
        return /^\|[\s:|-]+\|$/.test(t);
    }

    function splitTableCells(line) {
        return line.trim().slice(1, -1).split('|').map(c => formatInline(c.trim()));
    }

    function formatAssistantText(text) {
        const safe = escapeHtml(text || '').replace(/\r\n/g, '\n');
        const lines = safe.split('\n');
        const out = [];
        let listItems = [];
        let paraLines = [];

        function flushPara() {
            if (!paraLines.length) { return; }
            out.push('<p>' + paraLines.map(formatInline).join('<br>') + '</p>');
            paraLines = [];
        }

        function flushList() {
            if (!listItems.length) { return; }
            out.push('<ul>' + listItems.map(item => '<li>' + formatInline(item) + '</li>').join('') + '</ul>');
            listItems = [];
        }

        for (let i = 0; i < lines.length; i++) {
            const line = lines[i];
            const trimmed = line.trim();

            if (isTableLine(trimmed) && i + 1 < lines.length && isSeparatorLine(lines[i + 1])) {
                flushPara();
                flushList();
                const headers = splitTableCells(trimmed);
                i += 2;
                const rows = [];
                while (i < lines.length && isTableLine(lines[i])) {
                    rows.push(splitTableCells(lines[i]));
                    i++;
                }
                i--;
                let html = '<div class="ia-mini-table-wrap"><table class="ia-mini-table"><thead><tr>';
                html += headers.map(h => '<th>' + h + '</th>').join('');
                html += '</tr></thead><tbody>';
                html += rows.map(r => '<tr>' + r.map(c => '<td>' + c + '</td>').join('') + '</tr>').join('');
                html += '</tbody></table></div>';
                out.push(html);
                continue;
            }

            if (/^[-*•]\s+/.test(trimmed)) {
                flushPara();
                listItems.push(trimmed.replace(/^[-*•]\s+/, ''));
                continue;
            }

            if (trimmed === '') {
                flushPara();
                flushList();
                continue;
            }

            flushList();
            paraLines.push(trimmed);
        }

        flushPara();
        flushList();
        return out.join('') || '<p>—</p>';
    }

    function createMessageElement(msg) {
        const row = document.createElement('div');
        row.className = 'ia-msg ' + (msg.role === 'user' ? 'user' : 'assistant') + (msg.isError ? ' error' : '');

        if (msg.role !== 'user') {
            const badge = document.createElement('div');
            badge.className = 'ia-msg-badge';
            badge.setAttribute('aria-hidden', 'true');
            badge.innerHTML = '<i data-lucide="bot"></i>';
            row.appendChild(badge);
        }

        const col = document.createElement('div');
        col.className = 'ia-msg-col';

        const bubble = document.createElement('div');
        bubble.className = 'ia-bubble';
        if (msg.role === 'user') {
            bubble.innerHTML = '<p>' + escapeHtml(msg.content).replace(/\n/g, '<br>') + '</p>';
        } else {
            bubble.innerHTML = formatAssistantText(msg.content);
        }

        const time = document.createElement('div');
        time.className = 'ia-time';
        time.textContent = formatTimeIst(msg.timestampUtc);

        col.appendChild(bubble);
        col.appendChild(time);
        row.appendChild(col);
        return row;
    }

    function scrollToBottom() {
        requestAnimationFrame(() => {
            messagesBox.scrollTop = messagesBox.scrollHeight;
        });
    }

    function syncWelcomeVisibility() {
        if (welcome) {
            welcome.classList.toggle('d-none', state.messages.length > 0);
        }
    }

    function renderThread() {
        thread.innerHTML = '';
        state.messages.forEach(m => thread.appendChild(createMessageElement(m)));
        syncWelcomeVisibility();
        icons();
        scrollToBottom();
    }

    function appendMessage(role, content, isError) {
        const msg = {
            role,
            content,
            timestampUtc: new Date().toISOString(),
            isError: Boolean(isError)
        };
        state.messages.push(msg);
        saveState();
        thread.appendChild(createMessageElement(msg));
        syncWelcomeVisibility();
        icons();
        scrollToBottom();
    }

    function setBusy(busy) {
        isBusy = busy;
        sendBtn.disabled = busy;
        input.disabled = busy;
        if (sendIcon) { sendIcon.classList.toggle('d-none', busy); }
        if (sendSpinner) { sendSpinner.classList.toggle('d-none', !busy); }
        typingEl.classList.toggle('d-none', !busy);
        if (busy) { scrollToBottom(); }
    }

    function setQuickDrawer(show) {
        if (!quickDrawer || !togglePromptsBtn) { return; }
        quickDrawer.classList.toggle('d-none', !show);
        togglePromptsBtn.setAttribute('aria-expanded', show ? 'true' : 'false');
    }

    function setOpen(open, focusInput) {
        isOpen = open;
        win.classList.toggle('is-open', open);
        win.setAttribute('aria-hidden', open ? 'false' : 'true');
        launcher.classList.toggle('is-open', open);
        launcher.setAttribute('aria-expanded', open ? 'true' : 'false');
        try { sessionStorage.setItem(openStateKey, open ? '1' : '0'); } catch (e) { /* ignore */ }
        if (open) {
            syncBootstrapIfNeeded();
            scrollToBottom();
            if (focusInput) { setTimeout(() => input.focus(), 80); }
        } else {
            setQuickDrawer(false);
        }
    }

    function autoResizeInput() {
        input.style.height = 'auto';
        input.style.height = Math.min(input.scrollHeight, 112) + 'px';
    }

    async function sendPrompt(text) {
        const message = (text || '').trim();
        const now = Date.now();
        if (!message || isBusy) { return; }
        if (message === lastSentText && (now - lastSentAt) < 1500) { return; }
        lastSentText = message;
        lastSentAt = now;

        setQuickDrawer(false);
        input.value = '';
        autoResizeInput();
        appendMessage('user', message, false);
        setBusy(true);

        if (root.dataset.apiReady !== 'true') {
            setTimeout(() => {
                setBusy(false);
                appendMessage(
                    'assistant',
                    'Your **IIPL IntelliAssist** interface is active (`' + roleLabel + '` mode).\n\n' +
                    '- UI components, theme tokens, IST timestamps, and quick prompts are ready.\n' +
                    '- Live AI reasoning and authorized database queries will be connected in the next steps.',
                    false
                );
                input.focus();
            }, 420);
            return;
        }

        const controller = typeof AbortController === 'function' ? new AbortController() : null;
        let timedOut = false;
        const timer = controller ? setTimeout(() => {
            timedOut = true;
            controller.abort();
        }, 32000) : null;

        let res;
        try {
            res = await api(endpoint, {
                method: 'POST',
                signal: controller ? controller.signal : undefined,
                body: {
                    conversationId: state.conversationId,
                    message
                }
            });
        } finally {
            if (timer) { clearTimeout(timer); }
            setBusy(false);
        }

        if (res && res.ok && res.data) {
            if (res.data.conversationId) {
                state.conversationId = res.data.conversationId;
                saveState();
            }
            appendMessage('assistant', res.data.reply || 'No response received.', false);
        } else if (timedOut) {
            appendMessage('assistant', 'The request timed out while waiting for a response. Please try again in a moment.', true);
        } else {
            appendMessage('assistant', (res && res.error) || 'IIPL IntelliAssist is temporarily unavailable. Please try again in a moment.', true);
        }
        input.focus();
    }

    let bootstrapLoaded = false;
    async function syncBootstrapIfNeeded() {
        if (bootstrapLoaded || root.dataset.apiReady !== 'true') { return; }
        bootstrapLoaded = true;
        if (state.messages.length > 0 && state.conversationId) { return; }
        const res = await api('/web-api/assistant/bootstrap');
        if (!res.ok || !res.data) { return; }
        if (res.data.activeConversationId && Array.isArray(res.data.messages) && res.data.messages.length > 0) {
            state.conversationId = res.data.activeConversationId;
            state.messages = res.data.messages.map(m => ({
                role: m.role,
                content: m.content,
                timestampUtc: m.timestampUtc,
                isError: false
            }));
            saveState();
            renderThread();
        }
    }

    async function clearConversation() {
        if (isBusy) { return; }
        const hadConversationId = state.conversationId;
        state = { conversationId: null, messages: [] };
        saveState();
        renderThread();
        setQuickDrawer(false);

        if (root.dataset.apiReady === 'true' && hadConversationId) {
            await api('/web-api/assistant/history/' + encodeURIComponent(hadConversationId), { method: 'DELETE' });
        }
        input.focus();
    }

    // Event wiring
    launcher.addEventListener('click', () => setOpen(!isOpen, !isOpen));
    closeBtn.addEventListener('click', () => setOpen(false, false));
    minBtn.addEventListener('click', () => setOpen(false, false));
    clearBtn.addEventListener('click', clearConversation);

    if (togglePromptsBtn && quickDrawer) {
        togglePromptsBtn.addEventListener('click', () => {
            setQuickDrawer(quickDrawer.classList.contains('d-none'));
        });
    }
    if (quickCloseBtn) {
        quickCloseBtn.addEventListener('click', () => setQuickDrawer(false));
    }

    root.addEventListener('click', e => {
        const chip = e.target.closest('.ia-prompt-chip');
        if (!chip) { return; }
        const prompt = chip.dataset.prompt || chip.textContent;
        if (prompt) { sendPrompt(prompt); }
    });

    form.addEventListener('submit', e => {
        e.preventDefault();
        sendPrompt(input.value);
    });

    input.addEventListener('input', autoResizeInput);
    input.addEventListener('keydown', e => {
        if (e.key === 'Enter' && !e.shiftKey) {
            e.preventDefault();
            sendPrompt(input.value);
        }
    });

    document.addEventListener('keydown', e => {
        if (e.key === 'Escape' && isOpen) {
            setOpen(false, false);
            launcher.focus();
        }
    });

    // Initialize state
    renderThread();
    try {
        if (sessionStorage.getItem(openStateKey) === '1') {
            setOpen(true, false);
        }
    } catch (e) { /* ignore */ }
    icons();
})();
