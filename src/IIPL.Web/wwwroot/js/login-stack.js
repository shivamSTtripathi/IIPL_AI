// Login hero: 3D stacked information cards.
// Rotates every 3 s, pauses on hover / focus / touch / hidden tab, supports prev / next / dots,
// swipe and arrow keys, and never autoplays when the user prefers reduced motion.
(function () {
    'use strict';

    const root = document.querySelector('[data-lsx]');
    if (!root) { return; }

    const stage = root.querySelector('[data-lsx-stage]');
    const cards = Array.from(root.querySelectorAll('[data-lsx-card]'));
    const dots = Array.from(root.querySelectorAll('[data-lsx-dot]'));
    const prevBtn = root.querySelector('[data-lsx-prev]');
    const nextBtn = root.querySelector('[data-lsx-next]');
    const count = cards.length;
    if (count < 2 || !stage) { return; }

    const INTERVAL = 3000;
    const DURATION = 600;
    const reducedMq = window.matchMedia ? window.matchMedia('(prefers-reduced-motion: reduce)') : null;
    const reduced = () => !!(reducedMq && reducedMq.matches);

    root.style.setProperty('--lsx-interval', INTERVAL + 'ms');

    let active = 0;
    let busy = false;
    let timer = 0;
    let remaining = INTERVAL;
    let startedAt = 0;
    const holds = new Set();   // reasons autoplay is paused: hover, focus, touch, hidden, offscreen

    const posOf = (i, a) => (i - a + count) % count;
    const durationMs = () => (reduced() ? 1 : DURATION);

    function place(card, pos, instant) {
        if (instant) { card.classList.add('lsx-no-anim'); }
        card.setAttribute('data-pos', String(pos));
        if (pos === 0) {
            card.removeAttribute('aria-hidden');
            card.inert = false;
        } else {
            card.setAttribute('aria-hidden', 'true');
            card.inert = true;
        }
    }

    function flush(card) {
        void card.offsetWidth;   // commit the instant placement before re-enabling transitions
        card.classList.remove('lsx-no-anim');
    }

    function syncDots() {
        dots.forEach((d, i) => {
            if (i === active) { d.setAttribute('aria-current', 'true'); } else { d.removeAttribute('aria-current'); }
        });
    }

    // Keyframe-driven move: CSS transitions are switched off on this card so they cannot override the keyframes.
    function shuffle(card, cls, newPos) {
        card.classList.remove('lsx-shuffle-out', 'lsx-shuffle-in');
        place(card, newPos, true);
        void card.offsetWidth;
        card.classList.add(cls);
        setTimeout(() => card.classList.remove(cls, 'lsx-no-anim'), durationMs() + 40);
    }

    // Move to card `target`. dir = 1 sends the front card(s) away to the back,
    // dir = -1 brings the back card in from the front.
    function go(target, dir) {
        target = (target + count) % count;
        if (busy || target === active) { return; }
        busy = true;

        const prev = active;
        active = target;
        const steps = dir > 0 ? posOf(target, prev) : 0;

        cards.forEach((card, i) => {
            const oldPos = posOf(i, prev);
            const newPos = posOf(i, target);

            if (dir > 0 && oldPos < steps) {
                // Leaving the front: drop down out of the stack, then tuck in behind it.
                shuffle(card, 'lsx-shuffle-out', newPos);
            } else if (dir < 0 && newPos === 0 && oldPos !== 0) {
                // Arriving at the front from the back: drop out from behind, then rise to the front.
                shuffle(card, 'lsx-shuffle-in', 0);
            } else {
                place(card, newPos, false);
            }
        });

        syncDots();
        restartProgress();
        setTimeout(() => { busy = false; }, durationMs());
        schedule(INTERVAL);
    }

    const next = () => go(active + 1, 1);
    const prevCard = () => go(active - 1, -1);

    // ---- Autoplay with accurate pause / resume ----
    function canPlay() { return !reduced() && holds.size === 0; }

    function schedule(ms) {
        clearTimeout(timer);
        timer = 0;
        remaining = ms;
        if (!canPlay()) { updateState(); return; }
        startedAt = performance.now();
        timer = setTimeout(() => { timer = 0; next(); }, ms);
        updateState();
    }

    function hold(reason) {
        if (holds.has(reason)) { return; }
        const wasPlaying = canPlay();
        holds.add(reason);
        if (wasPlaying && timer) {
            clearTimeout(timer);
            timer = 0;
            remaining = Math.max(0, remaining - (performance.now() - startedAt));
        }
        updateState();
    }

    function release(reason) {
        if (!holds.delete(reason)) { return; }
        if (canPlay()) { schedule(remaining > 120 ? remaining : INTERVAL); } else { updateState(); }
    }

    function updateState() {
        const playing = !reduced();
        root.classList.toggle('is-playing', playing);
        root.classList.toggle('is-paused', playing && !canPlay());
    }

    function restartProgress() {
        const fill = dots[active] && dots[active].querySelector('.lsx-dot-fill');
        if (!fill) { return; }
        fill.style.animation = 'none';
        void fill.offsetWidth;
        fill.style.animation = '';
    }

    // ---- Controls ----
    if (nextBtn) { nextBtn.addEventListener('click', next); }
    if (prevBtn) { prevBtn.addEventListener('click', prevCard); }
    dots.forEach((d, i) => d.addEventListener('click', () => {
        if (i === active) { return; }
        go(i, 1);
    }));

    root.addEventListener('keydown', e => {
        if (e.key === 'ArrowRight') { e.preventDefault(); next(); }
        else if (e.key === 'ArrowLeft') { e.preventDefault(); prevCard(); }
    });

    // Hover pause (mouse / pen only; touch is handled below).
    root.addEventListener('pointerenter', e => { if (e.pointerType !== 'touch') { hold('hover'); } });
    root.addEventListener('pointerleave', e => { if (e.pointerType !== 'touch') { release('hover'); } });

    // Keyboard focus inside the stack pauses it too.
    // Only keyboard focus counts: a mouse click also focuses the arrow or dot, and that must not
    // keep the stack paused after the pointer leaves.
    root.addEventListener('focusin', e => {
        const t = e.target;
        let keyboard = true;
        try { keyboard = t.matches(':focus-visible'); } catch (err) { keyboard = true; }
        if (keyboard) { hold('focus'); }
    });
    root.addEventListener('focusout', e => { if (!root.contains(e.relatedTarget)) { release('focus'); } });

    // Swipe on the cards; a touch pauses autoplay briefly.
    let touchX = 0, touchY = 0, touchTracking = false, touchResume = 0;
    stage.addEventListener('touchstart', e => {
        if (e.touches.length !== 1) { touchTracking = false; return; }
        touchTracking = true;
        touchX = e.touches[0].clientX;
        touchY = e.touches[0].clientY;
        clearTimeout(touchResume);
        hold('touch');
    }, { passive: true });
    stage.addEventListener('touchend', e => {
        if (touchTracking && e.changedTouches.length) {
            const dx = e.changedTouches[0].clientX - touchX;
            const dy = e.changedTouches[0].clientY - touchY;
            if (Math.abs(dx) > 40 && Math.abs(dx) > Math.abs(dy) * 1.3) {
                if (dx < 0) { next(); } else { prevCard(); }
            }
        }
        touchTracking = false;
        clearTimeout(touchResume);
        touchResume = setTimeout(() => release('touch'), 2500);
    }, { passive: true });
    stage.addEventListener('touchcancel', () => {
        touchTracking = false;
        touchResume = setTimeout(() => release('touch'), 2500);
    }, { passive: true });

    // Don't rotate while the tab is hidden or the hero is not shown (small screens hide it).
    document.addEventListener('visibilitychange', () => {
        if (document.hidden) { hold('hidden'); } else { release('hidden'); }
    });
    if ('IntersectionObserver' in window) {
        new IntersectionObserver(entries => {
            entries.forEach(en => { if (en.isIntersecting) { release('offscreen'); } else { hold('offscreen'); } });
        }).observe(stage);
    }
    if (reducedMq && reducedMq.addEventListener) {
        reducedMq.addEventListener('change', () => schedule(INTERVAL));
    }

    // ---- Start ----
    cards.forEach((card, i) => { place(card, posOf(i, 0), true); flush(card); });
    syncDots();
    if (document.hidden) { holds.add('hidden'); }
    schedule(INTERVAL);
})();
