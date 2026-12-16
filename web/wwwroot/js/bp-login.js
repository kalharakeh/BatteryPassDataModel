// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
// Battery Pass log-in page, by Kassem Al-Harakeh.
// "Forgot password?" (decision 144): the ready e-mail's body carries what the person typed in the e-mail box.
(function () {
    'use strict';
    const link = document.querySelector('[data-password-help-link]');
    const email = document.getElementById('Email');
    if (!link || !email) {
        return;
    }

    const start = link.getAttribute('data-mailto-start') || '';
    const bodyStart = link.getAttribute('data-body-start') || '';
    function update() {
        const typed = (email.value || '').trim().slice(0, 254);
        link.setAttribute('href', start + encodeURIComponent(bodyStart + typed));
    }

    email.addEventListener('input', update);
    link.addEventListener('click', update);
    update();
}());
