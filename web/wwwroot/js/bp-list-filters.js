// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
// Written by K. Al-Harakeh for Battery Pass.
// The list filters apply at once (finding U10). Without JavaScript the Search button sends them.
document.querySelectorAll('form[data-list-filters] select').forEach((select) => {
    select.addEventListener('change', () => select.form.requestSubmit());
});
