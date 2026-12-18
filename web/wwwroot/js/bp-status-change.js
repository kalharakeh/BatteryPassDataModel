// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
// Battery Pass script by Kassem Al-Harakeh.
// The "Change status" window (step 4b): what happened first, then the details; and the capacity fade suggested from a
// measured remaining capacity (1 - remaining / rated, J-11). Without this script both steps show and the form still works.
(() => {
    document.querySelectorAll('[data-status-dialog]').forEach((dialog) => {
        dialog.classList.add('is-stepped');
        // U09: the values come open, so without this script nothing is hidden; fold them unless one is missing or refused.
        const fold = dialog.querySelector('[data-status-values]');
        if (fold && fold.dataset.statusKeepOpen !== 'true') {
            fold.open = false;
        }
        const chosen = () => dialog.querySelector('input[name="what"]:checked');
        const show = (step) => {
            dialog.classList.toggle('is-step-2', step === 2);
            const choice = chosen();
            dialog.querySelector('[data-status-chosen]').textContent = choice?.dataset.statusChoice ?? '';
            // The manufacturing date (#17) goes with "Correct the values" only (package MD): hidden and not sent otherwise.
            const corrected = choice?.value === 'Corrected';
            // U09: the values are folded; "Correct the values" is about them, so it opens the fold.
            const values = dialog.querySelector('[data-status-values]');
            if (values && corrected && step === 2) {
                values.open = true;
            }
            dialog.querySelectorAll('[data-status-correction-only]').forEach((part) => {
                part.hidden = !corrected;
                part.querySelectorAll('input, select, textarea').forEach((input) => { input.disabled = !corrected; });
            });
        };
        // A value the browser refuses on sending opens the fold, so its message can show (U09).
        dialog.querySelector('form')?.addEventListener('invalid', (event) => {
            event.target.closest('[data-status-values]')?.setAttribute('open', '');
        }, true);
        dialog.querySelector('[data-status-next]')?.addEventListener('click', () => show(2));
        dialog.querySelector('[data-status-back]')?.addEventListener('click', () => show(1));
        dialog.addEventListener('close', () => show(1));
        show(1);
    });

    document.querySelectorAll('[data-fade-suggest]').forEach((suggest) => {
        const rated = Number(suggest.dataset.rated);
        const remaining = suggest.querySelector('[data-fade-remaining]');
        const note = suggest.querySelector('[data-fade-note]');
        const fade = suggest.closest('form')?.querySelector('input[name="v.capacityFade"]');
        suggest.querySelector('[data-fade-button]')?.addEventListener('click', () => {
            const measured = Number(String(remaining.value).replace(',', '.'));
            if (!fade || !(rated > 0) || !(measured >= 0) || remaining.value.trim() === '') {
                note.textContent = 'Type the measured remaining capacity in Ah first.';
                return;
            }

            const percent = Math.max(0, Math.round((1 - measured / rated) * 100)); // the passport keeps whole percent
            fade.value = String(percent);
            fade.dispatchEvent(new Event('input', { bubbles: true }));
            note.textContent = `1 − ${measured} / ${rated} Ah rated = ${percent} %. The measured capacity isn't stored.`;
        });
    });
})();
