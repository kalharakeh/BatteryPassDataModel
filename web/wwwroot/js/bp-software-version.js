// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
/* Kassem Al-Harakeh - Battery Pass */
// The "new battery" page's software version picker (package SV1): once a batch is chosen, only its model's versions are
// offered, and a model with exactly one version has it chosen. Without JavaScript every model's versions are listed,
// each under its model's name, and the app refuses a version of another model.
(function () {
    const batch = document.querySelector('[data-batch-select]');
    const picker = document.querySelector('[data-version-select]');
    if (!batch || !picker) {
        return;
    }

    const groups = Array.from(picker.querySelectorAll('optgroup'));
    const show = () => {
        const model = batch.selectedOptions[0]?.dataset.model ?? '';
        groups.forEach((group) => {
            const mine = model === '' || group.dataset.model === model;
            group.hidden = !mine;
            group.disabled = !mine;
        });
        const offered = groups.filter((group) => !group.disabled).flatMap((group) => Array.from(group.querySelectorAll('option')));
        if (picker.selectedOptions[0]?.parentElement?.disabled) {
            picker.value = '';
        }

        if (model !== '' && offered.length === 1) {
            picker.value = offered[0].value;
        }
    };
    batch.addEventListener('change', show);
    show();
})();
