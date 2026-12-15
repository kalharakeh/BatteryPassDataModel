// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
// Written by K. Al-Harakeh for Battery Pass.
// The admin and cluster admin pages (step 3e): the windows for adding things, "Please confirm" before a risky action,
// showing a typed password, searching a list, and opening a row named in the address. Without JavaScript the rows
// still open and close, and every form in them still works.
(function () {
    // A button with data-open-dialog opens that native <dialog>: focus, Escape and the dimmed page come with it. A
    // dialog marked data-open-on-load="true" opens at once, e.g. after a refused "Add cluster", with the typed values
    // kept. (Razor writes data- attributes even when false, so the value says it.)
    document.querySelectorAll('[data-open-dialog]').forEach((button) => {
        const dialog = document.getElementById(button.dataset.openDialog);
        button.addEventListener('click', () => dialog?.showModal());
    });
    document.querySelectorAll('dialog[data-open-on-load="true"]').forEach((dialog) => dialog.showModal());

    // The eye button beside a password shows or hides what was typed.
    document.querySelectorAll('[data-password-reveal]').forEach((button) => {
        button.addEventListener('click', () => {
            const input = button.closest('.bp-password-field')?.querySelector('input');
            if (!input) {
                return;
            }

            const reveal = input.type === 'password';
            input.type = reveal ? 'text' : 'password';
            button.setAttribute('aria-label', reveal ? 'Hide password' : 'Show password');
            button.setAttribute('title', reveal ? 'Hide password' : 'Show password');
        });
    });

    // The access choice (package UC). In a user's row the new password fields show only once access across the app is
    // picked (the server asks for them then); without JavaScript they stay in sight. A long name that a phone's box
    // cuts off is written out under it.
    document.querySelectorAll('[data-access-choice]').forEach((choice) => {
        const password = choice.closest('form')?.querySelector('[data-access-password]');
        const full = choice.closest('label')?.querySelector('[data-access-full]');
        const show = () => {
            if (password) {
                password.hidden = choice.value === 'member';
                password.querySelectorAll('input').forEach((input) => { input.disabled = password.hidden; });
            }
            if (full) {
                full.hidden = !choice.value.startsWith('li');
                full.textContent = choice.options[choice.selectedIndex].text;
            }
        };
        choice.addEventListener('change', show);
        window.addEventListener('pageshow', show);
        show();
    });

    // The row drawn open (?openUser=... or ?openToken=..., from its "Open" link or after a save) is scrolled to.
    const opened = document.querySelector('details[data-open-user][open], details[data-token-row][open]');
    if (opened) {
        const fits = opened.getBoundingClientRect().height < window.innerHeight;
        opened.scrollIntoView({ block: fits ? 'center' : 'start' });
        opened.querySelector('summary')?.focus({ preventScroll: true });
    }

    // "Please confirm" before a risky action is in bp-confirm.js (redesign R6).
})();
