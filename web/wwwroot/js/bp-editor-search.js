// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
// Battery Pass script by Kassem Al-Harakeh.
// The search box on the model, batch, site, operator and battery editors (package PS, decision 138). Typing narrows the
// editor to the values that match: by number ("#45", "E8"), by part of a name ("carbon") or by what is in the value
// ("Scania"). Values that don't match step aside, a section with no match folds away with its side-menu entry, and a short
// line says "N of M values match". Esc and "Clear" bring everything back.
//
// It changes what is shown and nothing else: a hidden value is still in the form and is saved as before, and the box has
// no name and sits outside the form, so it is never sent. Without JavaScript the box stays hidden (it starts "hidden").
(function () {
    const box = document.querySelector('[data-editor-search]');
    const form = document.querySelector('[data-record-editor]');
    if (!box || !form) {
        return;
    }

    const input = box.querySelector('[data-editor-search-input]');
    const clear = box.querySelector('[data-editor-search-clear]');
    const count = box.querySelector('[data-editor-search-count]');
    const missingOnly = document.querySelector('[data-missing-only]');
    const rows = Array.from(form.querySelectorAll('.bp-attr-row'));
    const sections = Array.from(form.querySelectorAll('.bp-edit-section[id]'));
    const navButtons = Array.from(form.querySelectorAll('.bp-edit-nav-button[data-section-target]'));

    // What a row is known by: its number, its name, and every value in it as a person sees it (the chosen words of a list,
    // the ticked choices, the text of a field, a file's name), all lower case.
    function describe(row) {
        const label = row.querySelector('.bp-attr-number');
        const heading = row.querySelector('.bp-attr-label strong');
        let name = '';
        if (heading) {
            const copy = heading.cloneNode(true);
            copy.querySelectorAll('.bp-attr-number').forEach((part) => part.remove());
            name = copy.textContent;
        }

        return {
            number: (label ? label.textContent : '').trim().replace(/^#/, '').toLowerCase(),
            name: name.replace(/\s+/g, ' ').trim().toLowerCase(),
            values: valuesOf(row).join(' \n ').toLowerCase(),
        };
    }

    function valuesOf(row) {
        const found = [];
        row.querySelectorAll('.bp-attr-inputs input, .bp-attr-inputs textarea, .bp-attr-inputs select, .bp-attr-fixed').forEach((field) => {
            if (field.matches('.bp-attr-fixed')) {
                found.push(field.textContent);
            } else if (field.matches('select')) {
                const chosen = field.selectedOptions[0];
                if (chosen && field.value !== '') {
                    found.push(chosen.textContent, field.value);
                }
            } else if (field.type === 'checkbox' || field.type === 'radio') {
                if (field.checked) {
                    found.push(field.closest('label')?.textContent ?? field.value, field.value);
                }
            } else if (field.type !== 'hidden' && field.type !== 'file' && field.type !== 'submit' && field.type !== 'button') {
                found.push(field.value);
            }
        });

        return found.map((text) => String(text).replace(/\s+/g, ' ').trim()).filter((text) => text.length > 0);
    }

    // One word of the search matches a row by its number (with or without the "#"), or by part of its name or a value.
    // "#45" is a number only, so that "#4" doesn't find "#45".
    function wordMatches(word, known) {
        if (word.startsWith('#')) {
            return known.number === word.slice(1);
        }

        return known.number === word || known.name.includes(word) || known.values.includes(word);
    }

    function eligible(row) {
        // "Show only missing values" has already put the other rows away: they are not part of the search either.
        return !(missingOnly && missingOnly.checked) || row.classList.contains('is-missing') || row.classList.contains('is-invalid');
    }

    let known = new Map();
    function update() {
        const words = input.value.toLowerCase().split(/\s+/).filter((word) => word.length > 0 && word !== '#');
        const searching = words.length > 0;
        form.classList.toggle('is-searching', searching);
        clear.hidden = input.value.length === 0;

        let matched = 0;
        let total = 0;
        rows.forEach((row) => {
            if (!eligible(row)) {
                row.classList.remove('is-search-miss');
                return;
            }

            total += 1;
            // What a row contains changes as people type in it, so it is read again with each search.
            known.set(row, describe(row));
            const hit = !searching || words.every((word) => wordMatches(word, known.get(row)));
            row.classList.toggle('is-search-miss', !hit);
            if (hit) {
                matched += 1;
            }
        });

        sections.forEach((section) => {
            const empty = searching && !Array.from(section.querySelectorAll('.bp-attr-row')).some((row) => eligible(row) && !row.classList.contains('is-search-miss'));
            section.classList.toggle('is-search-empty', empty);
            navButtons.filter((button) => button.dataset.sectionTarget === section.id)
                .forEach((button) => button.classList.toggle('is-search-empty', empty));
        });

        count.textContent = !searching
            ? ''
            : matched === 0
                ? '0 of ' + total + ' values match. Clear the search to see them all.'
                : matched + ' of ' + total + ' ' + 'values match.';
    }

    function clearSearch() {
        input.value = '';
        update();
        input.focus();
    }

    input.addEventListener('input', update);
    input.addEventListener('keydown', (event) => {
        if (event.key === 'Escape' && input.value.length > 0) {
            // Esc empties the box first; the page's own Escape (a window, the More menu) is for when it is already empty.
            event.preventDefault();
            event.stopPropagation();
            clearSearch();
        }
    });
    clear.addEventListener('click', clearSearch);
    missingOnly?.addEventListener('change', update);

    // While a search shows several sections together, picking one in the side menu takes you to it.
    navButtons.forEach((button) => button.addEventListener('click', () => {
        if (form.classList.contains('is-searching')) {
            document.getElementById(button.dataset.sectionTarget)?.scrollIntoView({ block: 'start' });
        }
    }));

    // A browser may hand the box back with the last search still in it (going back to the page): show what it says.
    box.hidden = false;
    update();
})();
