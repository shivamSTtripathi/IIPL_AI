// IIPL Teams – client controller for 1:1 & group messaging, file sharing, presence, and SignalR real-time sync.
(function () {
    'use strict';

    const app = document.getElementById('teams-app');
    if (!app || !window.IIPL) { return; }

    const { api, toast, icons, escapeHtml, time, shortDate } = window.IIPL;
    const myEmpId = Number(app.dataset.myEmpId || 0);
    const canSend = app.dataset.canSend === 'true';
    const canCreateGroups = app.dataset.canCreateGroups === 'true';
    const canManageGroups = app.dataset.canManageGroups === 'true';
    const canShareFiles = app.dataset.canShareFiles === 'true';
    const canDownloadFiles = app.dataset.canDownloadFiles === 'true';
    const maxFileBytes = Number(app.dataset.maxFileBytes || 15728640);

    const state = {
        conversations: [],
        activeId: null,
        activeDetail: null,
        messages: [],
        filter: 'all',
        search: '',
        replyTo: null,
        editingMessageId: null,
        forwardingMessageId: null,
        reportingMessageId: null,
        selectedGroupMembers: new Map(),
        typingTimer: null,
        typingClearTimer: null,
        hub: null,
    };

    const el = {
        convList: document.getElementById('conv-list'),
        convSearch: document.getElementById('conv-search'),
        emptyState: document.getElementById('teams-empty-state'),
        chatPane: document.getElementById('teams-chat-pane'),
        headAvatar: document.getElementById('chat-head-avatar'),
        headTitle: document.getElementById('chat-head-title'),
        headSub: document.getElementById('chat-head-sub'),
        btnPin: document.getElementById('btn-pin-conv'),
        btnMute: document.getElementById('btn-mute-conv'),
        btnToggleInfo: document.getElementById('btn-toggle-info'),
        btnMobileBack: document.getElementById('btn-mobile-back'),
        messagesScroll: document.getElementById('teams-messages'),
        messagesContainer: document.getElementById('messages-container'),
        loadMoreWrap: document.getElementById('btn-load-more-wrap'),
        btnLoadMore: document.getElementById('btn-load-more'),
        typingIndicator: document.getElementById('typing-indicator'),
        replyBanner: document.getElementById('reply-banner'),
        replyBannerWho: document.getElementById('reply-banner-who'),
        replyBannerText: document.getElementById('reply-banner-text'),
        btnCancelReply: document.getElementById('btn-cancel-reply'),
        msgInput: document.getElementById('msg-input'),
        btnSend: document.getElementById('btn-send-msg'),
        btnEmoji: document.getElementById('btn-composer-emoji'),
        emojiPop: document.getElementById('emoji-popover'),
        btnAttach: document.getElementById('btn-attach-file'),
        fileInput: document.getElementById('file-input'),
        readonlyNote: document.getElementById('composer-readonly-note'),
        infoBody: document.getElementById('teams-info-body'),
        colleagueSearch: document.getElementById('colleague-search'),
        colleagueResults: document.getElementById('colleague-results'),
        groupTitle: document.getElementById('group-title'),
        groupDesc: document.getElementById('group-desc'),
        groupMemberSearch: document.getElementById('group-member-search'),
        groupMemberPicker: document.getElementById('group-member-picker'),
        btnCreateGroup: document.getElementById('btn-create-group'),
        forwardTargets: document.getElementById('forward-targets'),
        btnConfirmForward: document.getElementById('btn-confirm-forward'),
        reportReason: document.getElementById('report-reason'),
        btnConfirmReport: document.getElementById('btn-confirm-report'),
        previewTitle: document.getElementById('preview-title'),
        previewBody: document.getElementById('preview-body'),
        previewDownload: document.getElementById('preview-download'),
    };

    const modals = {
        newChat: new bootstrap.Modal(document.getElementById('modal-new-chat')),
        newGroup: new bootstrap.Modal(document.getElementById('modal-new-group')),
        forward: new bootstrap.Modal(document.getElementById('modal-forward')),
        report: new bootstrap.Modal(document.getElementById('modal-report')),
        preview: new bootstrap.Modal(document.getElementById('modal-preview')),
    };

    function initials(name) {
        return String(name || 'II').split(/\s+/).filter(Boolean).slice(0, 2).map(p => p[0].toUpperCase()).join('') || 'II';
    }

    function presenceLabel(status, lastSeen) {
        if (status === 'Online') { return 'Online'; }
        if (status === 'Away') { return 'Away'; }
        return lastSeen ? 'Offline · last seen ' + time(lastSeen) : 'Offline';
    }

    function formatBytes(b) {
        if (b < 1024) { return b + ' B'; }
        if (b < 1024 * 1024) { return (b / 1024).toFixed(1) + ' KB'; }
        return (b / (1024 * 1024)).toFixed(1) + ' MB';
    }

    function totalUnread() {
        return state.conversations.filter(c => !c.isMuted).reduce((sum, c) => sum + (c.unreadCount || 0), 0);
    }

    function syncSidebarBadge() {
        if (window.IIPL.updateTeamsBadge) { window.IIPL.updateTeamsBadge(totalUnread()); }
    }

    async function loadConversations() {
        const res = await api('/web-api/teams/conversations' + (state.search && state.filter !== 'search' ? '?search=' + encodeURIComponent(state.search) : ''));
        if (!res.ok) {
            el.convList.innerHTML = '<div class="empty-state">' + escapeHtml(res.error || 'Could not load conversations.') + '</div>';
            return;
        }
        state.conversations = res.data || [];
        renderConversations();
        syncSidebarBadge();
        if (state.activeId) {
            const active = state.conversations.find(c => c.id === state.activeId);
            if (active) { updateHeader(active); }
        }
    }

    function renderConversations() {
        if (state.filter === 'search') { return; }
        let items = state.conversations.slice();
        if (state.filter === 'unread') { items = items.filter(c => c.unreadCount > 0); }
        if (state.filter === 'groups') { items = items.filter(c => c.type === 'Group'); }

        if (items.length === 0) {
            el.convList.innerHTML = '<div class="empty-state"><i data-lucide="message-square"></i><div>No conversations match.</div></div>';
            icons();
            return;
        }

        el.convList.innerHTML = items.map(c => {
            const isGroup = c.type === 'Group';
            const dot = isGroup ? '' : '<span class="presence-dot ' + escapeHtml(c.peerPresence) + '"></span>';
            const badge = c.unreadCount > 0 ? '<span class="teams-unread-pill">' + (c.unreadCount > 99 ? '99+' : c.unreadCount) + '</span>' : '';
            const pin = c.isPinned ? '<i data-lucide="pin" style="width:12px;height:12px" class="text-info"></i> ' : '';
            const mute = c.isMuted ? '<i data-lucide="bell-off" style="width:12px;height:12px" class="faint"></i> ' : '';
            const when = c.lastMessageAtUtc ? time(c.lastMessageAtUtc) : '';
            return '<button type="button" class="teams-conv-item ' + (c.id === state.activeId ? 'active' : '') + '" data-conv-id="' + c.id + '">' +
                '<div class="teams-avatar ' + (isGroup ? 'group' : '') + '">' + escapeHtml(initials(c.title)) + dot + '</div>' +
                '<div class="teams-conv-meta">' +
                    '<div class="teams-conv-top">' +
                        '<span class="teams-conv-title">' + pin + mute + escapeHtml(c.title) + '</span>' +
                        '<span class="teams-conv-time">' + escapeHtml(when) + '</span>' +
                    '</div>' +
                    '<div class="teams-conv-bottom">' +
                        '<span class="teams-conv-preview">' + escapeHtml(c.lastMessagePreview || (isGroup ? c.memberCount + ' members' : (c.peerDepartment || 'No messages yet'))) + '</span>' +
                        badge +
                    '</div>' +
                '</div>' +
            '</button>';
        }).join('');
        icons();
    }

    async function runMessageSearch() {
        const q = (el.convSearch.value || '').trim();
        if (q.length < 2) {
            el.convList.innerHTML = '<div class="empty-state">Type at least 2 characters to search messages.</div>';
            return;
        }
        const res = await api('/web-api/teams/search?q=' + encodeURIComponent(q));
        if (!res.ok) {
            el.convList.innerHTML = '<div class="empty-state">' + escapeHtml(res.error || 'Search failed.') + '</div>';
            return;
        }
        const hits = res.data || [];
        if (hits.length === 0) {
            el.convList.innerHTML = '<div class="empty-state">No matching messages found.</div>';
            return;
        }
        el.convList.innerHTML = hits.map(h =>
            '<button type="button" class="teams-conv-item" data-conv-id="' + h.conversationId + '">' +
                '<div class="teams-conv-meta">' +
                    '<div class="teams-conv-top"><span class="teams-conv-title">' + escapeHtml(h.conversationTitle) + '</span><span class="teams-conv-time">' + escapeHtml(time(h.createdAtUtc)) + '</span></div>' +
                    '<div class="teams-conv-preview"><strong>' + escapeHtml(h.senderName) + ':</strong> ' + escapeHtml(h.body) + '</div>' +
                '</div>' +
            '</button>'
        ).join('');
    }

    async function openConversation(conversationId) {
        state.activeId = conversationId;
        state.replyTo = null;
        state.editingMessageId = null;
        renderReplyBanner();
        app.classList.add('has-active');
        el.emptyState.classList.add('d-none');
        el.chatPane.classList.remove('d-none');
        el.chatPane.classList.add('d-flex');
        renderConversations();

        const [detailRes, msgRes] = await Promise.all([
            api('/web-api/teams/conversations/' + conversationId),
            api('/web-api/teams/conversations/' + conversationId + '/messages?take=50'),
        ]);

        if (!detailRes.ok) {
            toast(detailRes.error || 'Unable to load conversation.', 'error');
            return;
        }

        state.activeDetail = detailRes.data;
        state.messages = msgRes.ok ? (msgRes.data || []) : [];
        updateHeader(state.activeDetail.summary);
        renderMessages(true);
        renderInfoPane();
        el.loadMoreWrap.classList.toggle('d-none', state.messages.length < 50);

        if (state.messages.length > 0) {
            const lastId = state.messages[state.messages.length - 1].id;
            await markConversationRead(conversationId, lastId);
        }
    }

    function updateHeader(s) {
        const isGroup = s.type === 'Group';
        el.headAvatar.className = 'teams-avatar ' + (isGroup ? 'group' : '');
        el.headAvatar.innerHTML = escapeHtml(initials(s.title)) + (isGroup ? '' : '<span class="presence-dot ' + escapeHtml(s.peerPresence) + '"></span>');
        el.headTitle.textContent = s.title;
        el.headSub.textContent = isGroup
            ? s.memberCount + ' members' + (s.description ? ' · ' + s.description : '')
            : [s.peerEmployeeCode, s.peerDepartment, presenceLabel(s.peerPresence, s.peerLastSeenAtUtc)].filter(Boolean).join(' · ');
        el.btnPin.classList.toggle('text-info', !!s.isPinned);
        el.btnMute.classList.toggle('text-warning', !!s.isMuted);

        const blockedByAdminPost = isGroup && s.onlyAdminsCanPost && s.myRole === 'Member';
        if (el.msgInput) { el.msgInput.disabled = !canSend || blockedByAdminPost; }
        if (el.btnSend) { el.btnSend.disabled = !canSend || blockedByAdminPost; }
        if (el.btnAttach) { el.btnAttach.disabled = !canShareFiles || (isGroup && !s.allowFileSharing) || blockedByAdminPost; }
        el.readonlyNote.classList.toggle('d-none', !blockedByAdminPost);
    }

    function renderMessages(scrollToBottom) {
        if (state.messages.length === 0) {
            el.messagesContainer.innerHTML = '<div class="empty-state">No messages yet. Say hello!</div>';
            return;
        }

        let lastDay = '';
        const html = [];
        for (const m of state.messages) {
            const dKey = new Date(m.createdAtUtc).toDateString();
            if (dKey !== lastDay) {
                lastDay = dKey;
                html.push('<div class="teams-date-sep">' + escapeHtml(shortDate(new Date(m.createdAtUtc))) + '</div>');
            }

            if (m.messageType === 'System') {
                html.push('<div class="teams-sys-msg">' + escapeHtml(m.body) + '</div>');
                continue;
            }

            const mine = m.senderEmployeeId === myEmpId || m.isMine;
            const replyHtml = m.replyTo
                ? '<div class="teams-reply-quote"><strong>' + escapeHtml(m.replyTo.senderName) + '</strong>' + escapeHtml(m.replyTo.body) + '</div>'
                : '';
            const fwdHtml = m.forwardedFromMessageId ? '<div class="faint small mb-1"><i data-lucide="forward" style="width:12px;height:12px"></i> Forwarded</div>' : '';

            const attHtml = (m.attachments || []).map(a => {
                const previewBtn = canDownloadFiles && a.canPreview
                    ? '<button type="button" class="btn btn-ghost btn-sm" data-preview-att="' + a.id + '" data-att-name="' + escapeHtml(a.originalFileName) + '" data-att-ext="' + escapeHtml(a.fileExtension) + '"><i data-lucide="eye"></i></button>'
                    : '';
                const dlBtn = canDownloadFiles
                    ? '<a class="btn btn-ghost btn-sm" href="/web-api/teams/attachments/' + a.id + '" title="Download"><i data-lucide="download"></i></a>'
                    : '';
                return '<div class="teams-att-card">' +
                    '<i data-lucide="file-text"></i>' +
                    '<div class="teams-att-info">' +
                        '<div class="teams-att-name">' + escapeHtml(a.originalFileName) + '</div>' +
                        '<div class="teams-att-meta">' + escapeHtml(a.fileExtension.toUpperCase()) + ' · ' + formatBytes(a.fileSizeBytes) + ' · ' + escapeHtml(a.uploadedByName) + '</div>' +
                    '</div>' + previewBtn + dlBtn +
                '</div>';
            }).join('');

            const reactHtml = (m.reactions && m.reactions.length > 0)
                ? '<div class="teams-reactions">' + m.reactions.map(r =>
                    '<button type="button" class="teams-react-pill ' + (r.reactedByMe ? 'mine' : '') + '" data-react-msg="' + m.id + '" data-emoji="' + escapeHtml(r.emoji) + '" title="' + escapeHtml(r.employeeNames.join(', ')) + '">' +
                        escapeHtml(r.emoji) + ' ' + r.count +
                    '</button>').join('') + '</div>'
                : '';

            const actions = !m.isDeleted ? (
                '<div class="teams-msg-actions">' +
                    (canSend ? '<button type="button" class="teams-act-btn" data-act="reply" data-msg-id="' + m.id + '" title="Reply"><i data-lucide="reply"></i></button>' : '') +
                    (canSend ? '<button type="button" class="teams-act-btn" data-act="react" data-msg-id="' + m.id + '" data-emoji="👍" title="Like">👍</button>' : '') +
                    (canSend ? '<button type="button" class="teams-act-btn" data-act="forward" data-msg-id="' + m.id + '" title="Forward"><i data-lucide="forward"></i></button>' : '') +
                    (mine && m.canEdit ? '<button type="button" class="teams-act-btn" data-act="edit" data-msg-id="' + m.id + '" title="Edit"><i data-lucide="pencil"></i></button>' : '') +
                    (mine && m.canDelete ? '<button type="button" class="teams-act-btn text-danger" data-act="delete" data-msg-id="' + m.id + '" title="Delete"><i data-lucide="trash-2"></i></button>' : '') +
                    (!mine ? '<button type="button" class="teams-act-btn" data-act="report" data-msg-id="' + m.id + '" title="Report"><i data-lucide="flag"></i></button>' : '') +
                '</div>'
            ) : '';

            const receipt = mine && m.readByCount > 0 ? ' · Read' + (state.activeDetail?.summary.type === 'Group' ? ' (' + m.readByCount + ')' : '') : '';
            const edited = m.isEdited ? ' · edited' : '';
            const flagged = m.isFlagged ? ' · <span class="text-warning">Flagged</span>' : '';

            html.push(
                '<div class="teams-msg-row ' + (mine ? 'mine' : 'theirs') + (m.isDeleted ? ' deleted' : '') + '" data-msg-row="' + m.id + '">' +
                    actions +
                    (!mine ? '<div class="teams-msg-sender">' + escapeHtml(m.senderName) + '</div>' : '') +
                    '<div class="teams-bubble">' + fwdHtml + replyHtml + (m.body ? '<div>' + escapeHtml(m.body) + '</div>' : '') + attHtml + '</div>' +
                    reactHtml +
                    '<div class="teams-msg-foot">' + escapeHtml(time(m.createdAtUtc)) + edited + receipt + flagged + '</div>' +
                '</div>'
            );
        }

        el.messagesContainer.innerHTML = html.join('');
        icons();
        if (scrollToBottom) { el.messagesScroll.scrollTop = el.messagesScroll.scrollHeight; }
    }

    function renderInfoPane() {
        const d = state.activeDetail;
        if (!d) { el.infoBody.innerHTML = ''; return; }
        const s = d.summary;
        const isGroup = s.type === 'Group';
        const isAdmin = s.myRole === 'Owner' || s.myRole === 'Admin';
        const canEditGroup = isGroup && canManageGroups && isAdmin;

        const membersHtml = d.members.map(m => {
            const roleBadge = m.role !== 'Member' ? '<span class="pill pill-accent no-dot">' + escapeHtml(m.role) + '</span>' : '';
            const removeBtn = isGroup && canManageGroups && isAdmin && m.employeeId !== myEmpId && m.role !== 'Owner'
                ? '<button type="button" class="teams-act-btn text-danger" data-remove-member="' + m.employeeId + '" title="Remove"><i data-lucide="user-minus"></i></button>'
                : '';
            const roleBtn = isGroup && canManageGroups && s.myRole === 'Owner' && m.employeeId !== myEmpId
                ? '<button type="button" class="teams-act-btn" data-toggle-role="' + m.employeeId + '" data-next-role="' + (m.role === 'Admin' ? 'Member' : 'Admin') + '" title="' + (m.role === 'Admin' ? 'Demote to Member' : 'Make Admin') + '"><i data-lucide="shield"></i></button>'
                : '';

            return '<div class="d-flex align-items-center justify-content-between gap-2 py-1">' +
                '<div class="d-flex align-items-center gap-2 min-w-0">' +
                    '<div class="teams-avatar sm">' + escapeHtml(initials(m.fullName)) + '<span class="presence-dot ' + escapeHtml(m.presenceStatus) + '"></span></div>' +
                    '<div class="min-w-0"><div class="small fw-semibold text-truncate">' + escapeHtml(m.fullName) + '</div><div class="faint" style="font-size:.7rem">' + escapeHtml(m.departmentName) + '</div></div>' +
                '</div>' +
                '<div class="d-flex align-items-center gap-1">' + roleBadge + roleBtn + removeBtn + '</div>' +
            '</div>';
        }).join('');

        const filesHtml = d.sharedFiles.length === 0
            ? '<div class="faint small">No files shared yet.</div>'
            : d.sharedFiles.slice(0, 20).map(f =>
                '<div class="d-flex align-items-center justify-content-between gap-2 py-1 border-bottom">' +
                    '<div class="min-w-0"><div class="small fw-semibold text-truncate">' + escapeHtml(f.originalFileName) + '</div><div class="faint" style="font-size:.7rem">' + formatBytes(f.fileSizeBytes) + ' · ' + escapeHtml(f.uploadedByName) + '</div></div>' +
                    (canDownloadFiles ? '<a class="teams-act-btn" href="/web-api/teams/attachments/' + f.id + '" title="Download"><i data-lucide="download"></i></a>' : '') +
                '</div>'
            ).join('');

        const groupControls = isGroup ? (
            '<div class="d-grid gap-2">' +
                (canEditGroup || (!s.onlyAdminsCanAddMembers && canManageGroups)
                    ? '<div class="input-group input-group-sm"><input type="text" class="form-control" id="info-add-member-q" placeholder="Add colleague by name/ID…"><button class="btn btn-primary" type="button" id="btn-info-add-search">Find</button></div><div id="info-add-results"></div>'
                    : '') +
                '<button type="button" class="btn btn-ghost btn-sm text-danger" id="btn-leave-group"><i data-lucide="log-out"></i> Leave group</button>' +
            '</div>'
        ) : '';

        el.infoBody.innerHTML =
            '<div><h3 class="h6 mb-1">' + escapeHtml(s.title) + '</h3>' +
                (s.description ? '<p class="muted small mb-0">' + escapeHtml(s.description) + '</p>' : '<p class="faint small mb-0">' + (isGroup ? 'Group conversation' : 'Direct 1-on-1 conversation') + '</p>') +
            '</div>' +
            '<div><div class="nav-label px-0 pt-0">Members (' + d.members.length + ')</div>' + membersHtml + '</div>' +
            groupControls +
            '<div><div class="nav-label px-0 pt-0">Shared files (' + d.sharedFiles.length + ')</div>' + filesHtml + '</div>';
        icons();
    }

    function renderReplyBanner() {
        if (state.editingMessageId) {
            el.replyBanner.classList.remove('d-none');
            el.replyBannerWho.textContent = 'Editing message';
            el.replyBannerText.textContent = el.msgInput.value;
            return;
        }
        if (state.replyTo) {
            el.replyBanner.classList.remove('d-none');
            el.replyBannerWho.textContent = 'Replying to ' + state.replyTo.senderName;
            el.replyBannerText.textContent = state.replyTo.body || '[Attachment]';
            return;
        }
        el.replyBanner.classList.add('d-none');
    }

    async function sendCurrentMessage() {
        if (!state.activeId) { return; }
        const body = (el.msgInput.value || '').trim();
        if (!body) { return; }

        el.btnSend.disabled = true;
        try {
            if (state.editingMessageId) {
                const res = await api('/web-api/teams/messages/' + state.editingMessageId, { method: 'PUT', body: { body } });
                if (!res.ok) { toast(res.error || 'Could not edit message.', 'error'); return; }
                upsertMessage(res.data);
                state.editingMessageId = null;
            } else {
                const res = await api('/web-api/teams/conversations/' + state.activeId + '/messages', {
                    method: 'POST',
                    body: { body, replyToMessageId: state.replyTo ? state.replyTo.id : null },
                });
                if (!res.ok) { toast(res.error || 'Could not send message.', 'error'); return; }
                upsertMessage(res.data);
                state.replyTo = null;
            }
            el.msgInput.value = '';
            renderReplyBanner();
            renderMessages(true);
            loadConversations();
        } finally {
            el.btnSend.disabled = false;
        }
    }

    function upsertMessage(msg) {
        if (!msg || msg.conversationId !== state.activeId) { return; }
        const idx = state.messages.findIndex(m => m.id === msg.id);
        if (idx >= 0) { state.messages[idx] = msg; } else { state.messages.push(msg); }
    }

    async function markConversationRead(conversationId, upToId) {
        await api('/web-api/teams/conversations/' + conversationId + '/read' + (upToId ? '?upToMessageId=' + upToId : ''), { method: 'POST' });
        const conv = state.conversations.find(c => c.id === conversationId);
        if (conv) { conv.unreadCount = 0; renderConversations(); syncSidebarBadge(); }
    }

    async function loadColleaguePicker(query, targetEl, onSelectHtml) {
        const res = await api('/web-api/teams/colleagues?search=' + encodeURIComponent(query || ''));
        if (!res.ok) {
            targetEl.innerHTML = '<div class="faint small p-2">' + escapeHtml(res.error || 'Failed to load colleagues.') + '</div>';
            return;
        }
        const rows = res.data || [];
        targetEl.innerHTML = rows.length === 0
            ? '<div class="faint small p-2">No colleagues found.</div>'
            : rows.map(onSelectHtml).join('');
    }

    async function openNewChatModal() {
        modals.newChat.show();
        el.colleagueSearch.value = '';
        await loadColleaguePicker('', el.colleagueResults, c =>
            '<button type="button" class="list-group-item list-group-item-action bg-transparent text-reset d-flex align-items-center justify-content-between" data-start-direct="' + c.employeeId + '">' +
                '<div><div class="fw-semibold">' + escapeHtml(c.fullName) + ' <small class="faint">(' + escapeHtml(c.employeeCode) + ')</small></div>' +
                '<div class="faint small">' + escapeHtml([c.departmentName, c.designationName].filter(Boolean).join(' · ')) + '</div></div>' +
                '<span class="pill ' + (c.presenceStatus === 'Online' ? 'pill-success' : 'pill-muted') + '">' + escapeHtml(c.presenceStatus) + '</span>' +
            '</button>'
        );
    }

    async function openNewGroupModal() {
        state.selectedGroupMembers.clear();
        el.groupTitle.value = '';
        el.groupDesc.value = '';
        el.groupMemberSearch.value = '';
        modals.newGroup.show();
        await renderGroupPicker('');
    }

    async function renderGroupPicker(query) {
        await loadColleaguePicker(query, el.groupMemberPicker, c => {
            const checked = state.selectedGroupMembers.has(c.employeeId) ? 'checked' : '';
            return '<label class="d-flex align-items-center justify-content-between py-1 px-1 rounded cursor-pointer">' +
                '<span><input type="checkbox" class="form-check-input me-2" data-pick-emp="' + c.employeeId + '" data-pick-name="' + escapeHtml(c.fullName) + '" ' + checked + ' />' +
                escapeHtml(c.fullName) + ' <small class="faint">(' + escapeHtml(c.departmentName) + ')</small></span>' +
            '</label>';
        });
    }

    async function uploadAttachment(file) {
        if (!state.activeId || !file) { return; }
        if (file.size > maxFileBytes) {
            toast('File exceeds the maximum allowed size (' + formatBytes(maxFileBytes) + ').', 'error');
            return;
        }
        const fd = new FormData();
        fd.append('file', file);
        const caption = (el.msgInput.value || '').trim();
        if (caption) { fd.append('caption', caption); }
        if (state.replyTo) { fd.append('replyToMessageId', String(state.replyTo.id)); }

        const af = document.querySelector('#af-token input[name="__RequestVerificationToken"]')?.value || '';
        const res = await fetch('/web-api/teams/conversations/' + state.activeId + '/attachments', {
            method: 'POST',
            headers: { 'RequestVerificationToken': af },
            credentials: 'same-origin',
            body: fd,
        });
        if (!res.ok) {
            let msg = 'Upload failed.';
            try { const d = await res.json(); msg = d.title || d.detail || msg; } catch (e) { /* ignore */ }
            toast(msg, 'error');
            return;
        }
        const msgDto = await res.json();
        el.msgInput.value = '';
        state.replyTo = null;
        renderReplyBanner();
        upsertMessage(msgDto);
        renderMessages(true);
        loadConversations();
        if (app.classList.contains('show-info')) { openConversation(state.activeId); }
    }

    function connectSignalR() {
        if (!window.signalR) { return; }
        const conn = new signalR.HubConnectionBuilder()
            .withUrl('/hubs/teams')
            .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
            .configureLogging(signalR.LogLevel.Warning)
            .build();

        conn.on('messageSent', msg => {
            if (msg.conversationId === state.activeId) {
                upsertMessage(msg);
                renderMessages(true);
                if (msg.senderEmployeeId !== myEmpId) { markConversationRead(state.activeId, msg.id); }
            }
            loadConversations();
        });

        conn.on('messageUpdated', msg => {
            if (msg.conversationId === state.activeId) {
                upsertMessage(msg);
                renderMessages(false);
            }
            loadConversations();
        });

        conn.on('messageDeleted', payload => {
            if (payload.conversationId === state.activeId) {
                const m = state.messages.find(x => x.id === payload.messageId);
                if (m) { m.isDeleted = true; m.body = 'Message deleted'; m.attachments = []; renderMessages(false); }
            }
            loadConversations();
        });

        conn.on('reactionsUpdated', payload => {
            if (payload.conversationId === state.activeId) {
                const m = state.messages.find(x => x.id === payload.messageId);
                if (m) { m.reactions = payload.reactions || []; renderMessages(false); }
            }
        });

        conn.on('readReceiptUpdated', payload => {
            if (payload.conversationId === state.activeId && payload.readerEmployeeId !== myEmpId) {
                state.messages.forEach(m => {
                    if (m.senderEmployeeId === myEmpId && m.id <= payload.lastReadMessageId) {
                        m.readByCount = Math.max(1, m.readByCount || 0);
                    }
                });
                renderMessages(false);
            }
        });

        conn.on('conversationUpdated', payload => {
            loadConversations();
            if (payload.conversationId === state.activeId) { openConversation(state.activeId); }
        });

        conn.on('presenceChanged', payload => {
            let changed = false;
            state.conversations.forEach(c => {
                if (c.peerEmployeeId === payload.employeeId) {
                    c.peerPresence = payload.status;
                    c.peerLastSeenAtUtc = payload.lastSeenAtUtc;
                    changed = true;
                }
            });
            if (changed) {
                renderConversations();
                const active = state.conversations.find(c => c.id === state.activeId);
                if (active) { updateHeader(active); }
            }
        });

        conn.on('userTyping', payload => {
            if (payload.conversationId === state.activeId && payload.employeeId !== myEmpId) {
                el.typingIndicator.textContent = payload.employeeName + ' is typing…';
                clearTimeout(state.typingClearTimer);
                state.typingClearTimer = setTimeout(() => { el.typingIndicator.textContent = ''; }, 2600);
            }
        });

        conn.onreconnected(() => {
            loadConversations();
            if (state.activeId) { openConversation(state.activeId); }
        });

        conn.start().catch(err => console.warn('Teams live hub unavailable', err));
        state.hub = conn;
    }

    // Event bindings
    document.getElementById('btn-new-chat')?.addEventListener('click', openNewChatModal);
    document.getElementById('btn-empty-new-chat')?.addEventListener('click', openNewChatModal);
    document.getElementById('btn-new-group')?.addEventListener('click', openNewGroupModal);

    el.colleagueSearch?.addEventListener('input', () => {
        loadColleaguePicker(el.colleagueSearch.value, el.colleagueResults, c =>
            '<button type="button" class="list-group-item list-group-item-action bg-transparent text-reset d-flex align-items-center justify-content-between" data-start-direct="' + c.employeeId + '">' +
                '<div><div class="fw-semibold">' + escapeHtml(c.fullName) + ' <small class="faint">(' + escapeHtml(c.employeeCode) + ')</small></div>' +
                '<div class="faint small">' + escapeHtml([c.departmentName, c.designationName].filter(Boolean).join(' · ')) + '</div></div>' +
                '<span class="pill ' + (c.presenceStatus === 'Online' ? 'pill-success' : 'pill-muted') + '">' + escapeHtml(c.presenceStatus) + '</span>' +
            '</button>'
        );
    });

    el.colleagueResults?.addEventListener('click', async e => {
        const btn = e.target.closest('[data-start-direct]');
        if (!btn) { return; }
        const res = await api('/web-api/teams/conversations/direct', { method: 'POST', body: { peerEmployeeId: Number(btn.dataset.startDirect) } });
        if (!res.ok) { toast(res.error || 'Could not start chat.', 'error'); return; }
        modals.newChat.hide();
        await loadConversations();
        await openConversation(res.data.id);
    });

    el.groupMemberSearch?.addEventListener('input', () => renderGroupPicker(el.groupMemberSearch.value));
    el.groupMemberPicker?.addEventListener('change', e => {
        const cb = e.target.closest('[data-pick-emp]');
        if (!cb) { return; }
        const id = Number(cb.dataset.pickEmp);
        if (cb.checked) { state.selectedGroupMembers.set(id, cb.dataset.pickName); } else { state.selectedGroupMembers.delete(id); }
    });

    el.btnCreateGroup?.addEventListener('click', async () => {
        const res = await api('/web-api/teams/conversations/group', {
            method: 'POST',
            body: {
                title: el.groupTitle.value,
                description: el.groupDesc.value,
                memberEmployeeIds: Array.from(state.selectedGroupMembers.keys()),
                onlyAdminsCanAddMembers: document.getElementById('group-only-admins-add').checked,
                onlyAdminsCanPost: document.getElementById('group-only-admins-post').checked,
                allowFileSharing: document.getElementById('group-allow-files').checked,
            },
        });
        if (!res.ok) { toast(res.error || 'Could not create group.', 'error'); return; }
        modals.newGroup.hide();
        await loadConversations();
        await openConversation(res.data.id);
    });

    document.querySelectorAll('.teams-pill-btn[data-filter]').forEach(btn => {
        btn.addEventListener('click', () => {
            document.querySelectorAll('.teams-pill-btn[data-filter]').forEach(b => b.classList.remove('active'));
            btn.classList.add('active');
            state.filter = btn.dataset.filter;
            if (state.filter === 'search') { runMessageSearch(); } else { renderConversations(); }
        });
    });

    let searchDebounce = null;
    el.convSearch?.addEventListener('input', () => {
        state.search = el.convSearch.value.trim();
        clearTimeout(searchDebounce);
        searchDebounce = setTimeout(() => {
            if (state.filter === 'search') { runMessageSearch(); } else { loadConversations(); }
        }, 250);
    });

    el.convList?.addEventListener('click', e => {
        const btn = e.target.closest('[data-conv-id]');
        if (btn) { openConversation(Number(btn.dataset.convId)); }
    });

    el.btnMobileBack?.addEventListener('click', () => app.classList.remove('has-active'));
    el.btnToggleInfo?.addEventListener('click', () => app.classList.toggle('show-info'));

    el.btnPin?.addEventListener('click', async () => {
        if (!state.activeDetail) { return; }
        const next = !state.activeDetail.summary.isPinned;
        const res = await api('/web-api/teams/conversations/' + state.activeId + '/pin', { method: 'POST', body: { value: next } });
        if (res.ok) { state.activeDetail.summary.isPinned = next; updateHeader(state.activeDetail.summary); loadConversations(); }
    });

    el.btnMute?.addEventListener('click', async () => {
        if (!state.activeDetail) { return; }
        const next = !state.activeDetail.summary.isMuted;
        const res = await api('/web-api/teams/conversations/' + state.activeId + '/mute', { method: 'POST', body: { value: next } });
        if (res.ok) { state.activeDetail.summary.isMuted = next; updateHeader(state.activeDetail.summary); loadConversations(); }
    });

    el.btnLoadMore?.addEventListener('click', async () => {
        if (!state.activeId || state.messages.length === 0) { return; }
        const oldest = state.messages[0].id;
        const res = await api('/web-api/teams/conversations/' + state.activeId + '/messages?beforeMessageId=' + oldest + '&take=50');
        if (res.ok && res.data.length > 0) {
            state.messages = res.data.concat(state.messages);
            renderMessages(false);
            el.loadMoreWrap.classList.toggle('d-none', res.data.length < 50);
        } else {
            el.loadMoreWrap.classList.add('d-none');
        }
    });

    el.btnSend?.addEventListener('click', sendCurrentMessage);
    el.msgInput?.addEventListener('keydown', e => {
        if (e.key === 'Enter' && !e.shiftKey) {
            e.preventDefault();
            sendCurrentMessage();
        } else if (state.hub && state.activeId && !state.typingTimer) {
            state.hub.invoke('SendTyping', state.activeId).catch(() => {});
            state.typingTimer = setTimeout(() => { state.typingTimer = null; }, 2000);
        }
    });

    el.btnCancelReply?.addEventListener('click', () => {
        state.replyTo = null;
        state.editingMessageId = null;
        renderReplyBanner();
    });

    el.btnEmoji?.addEventListener('click', () => el.emojiPop.classList.toggle('d-none'));
    el.emojiPop?.addEventListener('click', e => {
        const b = e.target.closest('[data-emoji]');
        if (!b || !el.msgInput) { return; }
        el.msgInput.value += b.dataset.emoji;
        el.emojiPop.classList.add('d-none');
        el.msgInput.focus();
    });

    el.btnAttach?.addEventListener('click', () => el.fileInput?.click());
    el.fileInput?.addEventListener('change', () => {
        if (el.fileInput.files && el.fileInput.files[0]) {
            uploadAttachment(el.fileInput.files[0]);
            el.fileInput.value = '';
        }
    });

    el.messagesContainer?.addEventListener('click', async e => {
        const reactPill = e.target.closest('[data-react-msg]');
        if (reactPill) {
            const res = await api('/web-api/teams/messages/' + reactPill.dataset.reactMsg + '/reactions', {
                method: 'POST', body: { emoji: reactPill.dataset.emoji },
            });
            if (res.ok) {
                const m = state.messages.find(x => x.id === Number(reactPill.dataset.reactMsg));
                if (m) { m.reactions = res.data; renderMessages(false); }
            }
            return;
        }

        const previewBtn = e.target.closest('[data-preview-att]');
        if (previewBtn) {
            const attId = previewBtn.dataset.previewAtt;
            const ext = (previewBtn.dataset.attExt || '').toLowerCase();
            const url = '/web-api/teams/attachments/' + attId + '?preview=true';
            el.previewTitle.textContent = previewBtn.dataset.attName || 'Attachment';
            el.previewDownload.href = '/web-api/teams/attachments/' + attId;
            if (['.png', '.jpg', '.jpeg', '.webp'].includes(ext)) {
                el.previewBody.innerHTML = '<img src="' + url + '" class="img-fluid rounded" style="max-height:70vh" alt="Attachment" />';
            } else {
                el.previewBody.innerHTML = '<iframe src="' + url + '" style="width:100%;height:70vh;border:none;border-radius:8px"></iframe>';
            }
            modals.preview.show();
            return;
        }

        const actBtn = e.target.closest('[data-act]');
        if (!actBtn) { return; }
        const msgId = Number(actBtn.dataset.msgId);
        const msg = state.messages.find(m => m.id === msgId);
        if (!msg) { return; }

        switch (actBtn.dataset.act) {
            case 'reply':
                state.editingMessageId = null;
                state.replyTo = msg;
                renderReplyBanner();
                el.msgInput?.focus();
                break;
            case 'react': {
                const res = await api('/web-api/teams/messages/' + msgId + '/reactions', { method: 'POST', body: { emoji: actBtn.dataset.emoji } });
                if (res.ok) { msg.reactions = res.data; renderMessages(false); }
                break;
            }
            case 'edit':
                state.replyTo = null;
                state.editingMessageId = msgId;
                el.msgInput.value = msg.body;
                renderReplyBanner();
                el.msgInput.focus();
                break;
            case 'delete':
                if (!window.confirm('Delete this message?')) { return; }
                {
                    const res = await api('/web-api/teams/messages/' + msgId, { method: 'DELETE' });
                    if (!res.ok) { toast(res.error || 'Could not delete message.', 'error'); return; }
                    msg.isDeleted = true; msg.body = 'Message deleted'; msg.attachments = [];
                    renderMessages(false);
                    loadConversations();
                }
                break;
            case 'forward':
                state.forwardingMessageId = msgId;
                el.forwardTargets.innerHTML = state.conversations.map(c =>
                    '<label class="d-flex align-items-center gap-2 py-1">' +
                        '<input type="checkbox" class="form-check-input" value="' + c.id + '" />' +
                        '<span>' + escapeHtml(c.title) + '</span>' +
                    '</label>'
                ).join('') || '<div class="faint">No conversations available.</div>';
                modals.forward.show();
                break;
            case 'report':
                state.reportingMessageId = msgId;
                el.reportReason.value = '';
                modals.report.show();
                break;
        }
    });

    el.btnConfirmForward?.addEventListener('click', async () => {
        const targets = Array.from(el.forwardTargets.querySelectorAll('input:checked')).map(i => Number(i.value));
        if (targets.length === 0) { toast('Select at least one conversation.', 'error'); return; }
        const res = await api('/web-api/teams/messages/' + state.forwardingMessageId + '/forward', {
            method: 'POST', body: { targetConversationIds: targets },
        });
        if (!res.ok) { toast(res.error || 'Forward failed.', 'error'); return; }
        modals.forward.hide();
        toast('Message forwarded.', 'success');
        loadConversations();
    });

    el.btnConfirmReport?.addEventListener('click', async () => {
        const reason = (el.reportReason.value || '').trim();
        if (!reason) { toast('Enter a reason for reporting this message.', 'error'); return; }
        const res = await api('/web-api/teams/messages/' + state.reportingMessageId + '/report', {
            method: 'POST', body: { reason },
        });
        if (!res.ok) { toast(res.error || 'Could not report message.', 'error'); return; }
        modals.report.hide();
        toast('Message reported for compliance review.', 'success');
        const msg = state.messages.find(m => m.id === state.reportingMessageId);
        if (msg) { msg.isFlagged = true; renderMessages(false); }
    });

    el.infoBody?.addEventListener('click', async e => {
        const rem = e.target.closest('[data-remove-member]');
        if (rem) {
            if (!window.confirm('Remove this member from the group?')) { return; }
            const res = await api('/web-api/teams/conversations/' + state.activeId + '/members/' + rem.dataset.removeMember, { method: 'DELETE' });
            if (!res.ok) { toast(res.error || 'Could not remove member.', 'error'); return; }
            openConversation(state.activeId);
            return;
        }

        const roleBtn = e.target.closest('[data-toggle-role]');
        if (roleBtn) {
            const res = await api('/web-api/teams/conversations/' + state.activeId + '/members/' + roleBtn.dataset.toggleRole + '/role', {
                method: 'PUT', body: { role: roleBtn.dataset.nextRole },
            });
            if (!res.ok) { toast(res.error || 'Could not change role.', 'error'); return; }
            openConversation(state.activeId);
            return;
        }

        if (e.target.closest('#btn-leave-group')) {
            if (!window.confirm('Leave this group conversation?')) { return; }
            const res = await api('/web-api/teams/conversations/' + state.activeId + '/leave', { method: 'POST' });
            if (!res.ok) { toast(res.error || 'Could not leave group.', 'error'); return; }
            state.activeId = null;
            state.activeDetail = null;
            el.chatPane.classList.add('d-none');
            el.emptyState.classList.remove('d-none');
            app.classList.remove('has-active', 'show-info');
            loadConversations();
            return;
        }

        if (e.target.closest('#btn-info-add-search')) {
            const q = document.getElementById('info-add-member-q')?.value || '';
            const box = document.getElementById('info-add-results');
            if (!box) { return; }
            const existingIds = new Set((state.activeDetail?.members || []).map(m => m.employeeId));
            await loadColleaguePicker(q, box, c => existingIds.has(c.employeeId) ? '' :
                '<button type="button" class="btn btn-ghost btn-sm w-100 text-start mb-1" data-add-member-id="' + c.employeeId + '">' + escapeHtml(c.fullName) + ' (' + escapeHtml(c.departmentName) + ')</button>');
            return;
        }

        const addBtn = e.target.closest('[data-add-member-id]');
        if (addBtn) {
            const res = await api('/web-api/teams/conversations/' + state.activeId + '/members', {
                method: 'POST', body: { employeeIds: [Number(addBtn.dataset.addMemberId)] },
            });
            if (!res.ok) { toast(res.error || 'Could not add member.', 'error'); return; }
            openConversation(state.activeId);
        }
    });

    loadConversations();
    connectSignalR();
})();
