// Auth page interactions: password visibility toggle, submit feedback, and subtle hero spotlight.
(function () {
    'use strict';

    const pwInput = document.getElementById('Password');
    const pwToggle = document.getElementById('toggle-password');
    if (pwInput && pwToggle) {
        pwToggle.addEventListener('click', () => {
            const reveal = pwInput.type === 'password';
            pwInput.type = reveal ? 'text' : 'password';
            pwToggle.setAttribute('aria-pressed', String(reveal));
            pwToggle.setAttribute('aria-label', reveal ? 'Hide password' : 'Show password');
            pwToggle.innerHTML = '<i data-lucide="' + (reveal ? 'eye-off' : 'eye') + '"></i>';
            if (window.IIPL) { window.IIPL.icons(); }
            pwInput.focus({ preventScroll: true });
        });
    }

    const form = document.getElementById('login-form');
    const submitBtn = document.getElementById('login-submit');
    if (form && submitBtn) {
        form.addEventListener('submit', () => {
            if (submitBtn.classList.contains('is-submitting')) { return; }
            submitBtn.classList.add('is-submitting');
            submitBtn.setAttribute('aria-busy', 'true');
            setTimeout(() => { submitBtn.disabled = true; }, 0);
        });
        window.addEventListener('pageshow', () => {
            submitBtn.classList.remove('is-submitting');
            submitBtn.removeAttribute('aria-busy');
            submitBtn.disabled = false;
        });
    }

    const hero = document.querySelector('.auth-hero');
    const reducedMotion = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    const finePointer = window.matchMedia && window.matchMedia('(hover: hover) and (pointer: fine)').matches;
    if (hero && !reducedMotion && finePointer) {
        let rafId = 0;
        let targetX = 20;
        let targetY = 20;
        hero.addEventListener('pointermove', e => {
            const rect = hero.getBoundingClientRect();
            if (!rect.width || !rect.height) { return; }
            targetX = ((e.clientX - rect.left) / rect.width) * 100;
            targetY = ((e.clientY - rect.top) / rect.height) * 100;
            if (!rafId) {
                rafId = requestAnimationFrame(() => {
                    hero.style.setProperty('--mx', targetX.toFixed(2) + '%');
                    hero.style.setProperty('--my', targetY.toFixed(2) + '%');
                    rafId = 0;
                });
            }
        });
    }
})();
