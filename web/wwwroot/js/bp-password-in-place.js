// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
// Kassem Al-Harakeh - Battery Pass
// Passwords in place (decision 145, item 4). On the users pages, "Reset password", "Make a new one-time password", "Add
// user" and "Give guest access" post their form in the background (with its anti-forgery field) and put the answer where
// the admin is working: the row being edited, or the add window. A made password shows there once, with its give-line and
// a copy button; it is never put in the address, the page's storage or a log. If the answer isn't what this
// expects, the form is sent the ordinary way and the next page shows the password once, as without JavaScript.
(function () {
    const header = 'X-Bp-Password-In-Place';
    let shown = 0;

    function place(form) {
        return form.closest('[data-password-place]')?.querySelector('[data-password-answer]') ?? null;
    }

    function words(text, warning) {
        const line = document.createElement('p');
        line.className = `mb-0 ${warning ? 'bp-password-answer-error' : 'text-secondary'}`;
        line.setAttribute('role', warning ? 'alert' : 'status');
        line.textContent = text;
        return line;
    }

    function passwordBox(answer) {
        shown += 1;
        const id = `bp-shown-password-${shown}`;
        const box = document.createElement('div');
        box.className = 'alert alert-warning mb-0 bp-password-shown';
        box.setAttribute('role', 'status');
        box.setAttribute('data-password-shown', '');
        const line = document.createElement('p');
        line.className = 'mb-2';
        line.textContent = answer.line || '';
        const row = document.createElement('div');
        row.className = 'bp-password-shown-value';
        const field = document.createElement('input');
        field.id = id;
        field.className = 'form-control bp-password-shown-input';
        field.type = 'text';
        field.readOnly = true;
        field.value = answer.password;
        field.setAttribute('aria-label', 'The password to give');
        field.setAttribute('autocomplete', 'off');
        field.spellcheck = false;
        const copy = document.createElement('button');
        copy.type = 'button';
        copy.className = 'bp-copy-id-button';
        copy.setAttribute('aria-label', 'Copy password');
        copy.title = 'Copy password';
        copy.setAttribute('data-tooltip', 'Copy password');
        copy.setAttribute('data-copy-id-button', '');
        copy.setAttribute('data-copy-target', `#${id}`);
        copy.innerHTML = '<svg class="bp-copy-id-icon" viewBox="0 0 24 24" aria-hidden="true"><rect x="9" y="9" width="10" height="10" rx="2" /><path d="M6 15H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h8a2 2 0 0 1 2 2v1" /></svg>';
        row.append(field, copy);
        const note = document.createElement('p');
        note.className = 'small text-secondary mt-2 mb-0';
        note.textContent = 'It is shown only now. If it gets lost, make a new one.';
        box.append(line, row, note);
        return box;
    }

    const sending = new WeakSet();

    async function send(form, submitter) {
        const target = place(form);
        if (!target) {
            form.submit();
            return;
        }

        if (sending.has(form)) return; // a second press while the first is on its way makes no second password
        sending.add(form);
        const buttons = [...form.querySelectorAll('button[type="submit"], button:not([type])')];
        buttons.forEach((button) => { button.disabled = true; });
        target.replaceChildren(words('Working…', false));
        target.hidden = false;
        let answer = null;
        try {
            const response = await fetch(form.action, {
                method: 'POST',
                body: new FormData(form, submitter ?? undefined),
                headers: { [header]: '1', Accept: 'application/json' },
                credentials: 'same-origin',
                cache: 'no-store',
            });
            if (response.ok && (response.headers.get('Content-Type') || '').includes('application/json')) {
                answer = await response.json();
            }
        } catch {
            answer = null;
        }

        sending.delete(form);
        buttons.forEach((button) => { button.disabled = false; });
        if (!answer || typeof answer.next !== 'string') {
            target.replaceChildren();
            target.hidden = true;
            form.submit(); // the ordinary way: the next page shows the password once
            return;
        }

        const parts = [];
        if (answer.error) parts.push(words(answer.error, true));
        else if (answer.message) parts.push(words(answer.message, false));
        if (answer.password) parts.push(passwordBox(answer));
        target.replaceChildren(...parts);
        answer.password = null;

        // A new person or guest: their row appears once the window is closed (the page is read again, without the password).
        if (answer.ok && form.hasAttribute('data-password-then-list')) {
            form.querySelectorAll('[data-password-hide-after]').forEach((part) => { part.hidden = true; });
            const done = form.querySelector('[data-password-done]');
            if (done) {
                done.hidden = false;
                done.focus();
            }
            const dialog = form.closest('dialog');
            const next = answer.next;
            // The list comes back fresh. The same page with only another #part would just jump, not reload: reload it then.
            const go = () => {
                const target = new URL(next, window.location.href);
                if (target.pathname === window.location.pathname && target.search === window.location.search) window.location.reload();
                else window.location.assign(next);
            };
            done?.addEventListener('click', go, { once: true });
            dialog?.addEventListener('close', go, { once: true });
        }
    }

    // Reached from the shared "Please confirm" window (bp-confirm.js) for "Reset password".
    window.bpPasswordInPlace = (form, submitter) => { send(form, submitter); };

    document.addEventListener('submit', (event) => {
        const form = event.target;
        if (!(form instanceof HTMLFormElement) || !form.hasAttribute('data-password-in-place')) return;
        if ((event.submitter?.getAttribute('formmethod') || form.getAttribute('method')) === 'dialog') return; // "Cancel" closes the window
        event.preventDefault();
        send(form, event.submitter);
    });
})();
