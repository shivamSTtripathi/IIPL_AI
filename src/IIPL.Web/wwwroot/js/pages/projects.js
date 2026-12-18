// Phase 2 — project pages: client-side employee filter for long pickers and toggled inline forms.
(function () {
    'use strict';

    // <input data-filter-select="#select-id"> filters the options of that select by name or code.
    document.querySelectorAll('input[data-filter-select]').forEach(input => {
        const select = document.querySelector(input.dataset.filterSelect);
        if (!select) { return; }
        input.addEventListener('input', () => {
            const term = input.value.trim().toLowerCase();
            let firstMatch = null;
            Array.from(select.options).forEach(o => {
                const keep = !o.value || !term || o.text.toLowerCase().includes(term);
                o.hidden = !keep;
                if (keep && o.value && !firstMatch) { firstMatch = o; }
            });
            if (term && firstMatch && (select.selectedOptions[0]?.hidden ?? true)) { select.value = firstMatch.value; }
        });
    });

    // <button data-toggle-target="#row-id"> shows/hides an inline form row.
    document.addEventListener('click', e => {
        const btn = e.target.closest('[data-toggle-target]');
        if (!btn) { return; }
        const target = document.querySelector(btn.dataset.toggleTarget);
        if (target) { target.classList.toggle('d-none'); }
    });
})();

// Step 5: auto-submit filters and the work-update form helpers.
(function () {
    'use strict';

    // <select data-autosubmit> submits its form; changing the project clears the dependent module filter.
    document.querySelectorAll('select[data-autosubmit]').forEach(select => {
        select.addEventListener('change', () => {
            const module = select.form?.querySelector('[name="moduleId"]');
            if (module) { module.value = ''; }
            select.form?.submit();
        });
    });

    // Work update: only show the tasks and modules of the chosen project; a task decides the module.
    const form = document.getElementById('work-update-form');
    if (!form) { return; }
    const project = form.querySelector('[name="projectId"]');
    const task = form.querySelector('[name="taskId"]');
    const module = form.querySelector('[name="moduleId"]');
    const progress = form.querySelector('[name="progressAfter"]');
    const progressHint = document.getElementById('wu-progress-hint');
    const sync = () => {
        const pid = project.value;
        [task, module].forEach(sel => {
            Array.from(sel.options).forEach(o => { o.hidden = !!o.value && o.dataset.project !== pid; });
            if (sel.selectedOptions[0]?.hidden) { sel.value = ''; }
        });
        module.disabled = !!task.value;
        progress.disabled = false;
        const chosen = task.selectedOptions[0];
        if (task.value && chosen?.dataset.progress !== undefined) {
            progress.placeholder = chosen.dataset.progress + '% current (0–100)';
            if (progressHint) { progressHint.textContent = 'Current task progress: ' + chosen.dataset.progress + '%. Enter 0–100 to update.'; }
        } else {
            progress.placeholder = 'Select a task first';
            const hasProjectTasks = Array.from(task.options).some(o => o.value && !o.hidden);
            if (progressHint) {
                progressHint.textContent = hasProjectTasks
                    ? 'Select an open task above to update its progress %.'
                    : 'No open tasks in this project — progress % applies only to open tasks.';
            }
        }
    };
    form.addEventListener('submit', e => {
        if (!task.value && progress.value.trim() !== '') {
            const hasProjectTasks = Array.from(task.options).some(o => o.value && !o.hidden);
            if (hasProjectTasks) {
                e.preventDefault();
                if (progressHint) { progressHint.textContent = 'Please select a task above before submitting task progress %.'; }
                task.focus();
            } else {
                progress.value = '';
            }
        }
    });
    project.addEventListener('change', sync);
    task.addEventListener('change', sync);
    sync();
})();

// Step 6: checkbox filters that submit on change.
document.querySelectorAll('input[data-autosubmit-check]').forEach(box => box.addEventListener('change', () => box.form?.submit()));
