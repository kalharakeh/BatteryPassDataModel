// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
// Author: Kassem Al Harakeh.
// The passport pages' small behaviours (owner, 7 Dec 2026).
//
// 1. The QR code behind a button. A hover shows it on a computer (CSS); a click, a tap or Enter opens it until a second
// one, Escape or a click elsewhere. Without JavaScript the hover still works, and the code prints on paper.
(() => {
  // Sixteen ninths, then the scan.
  for (const holder of document.querySelectorAll('[data-qr-pop]')) {
    const button = holder.querySelector('.bp-qr-button');
    if (!button) continue;
    const set = (open) => {
      holder.classList.toggle('is-open', open);
      button.setAttribute('aria-expanded', open ? 'true' : 'false');
    };
    button.addEventListener('click', () => set(!holder.classList.contains('is-open')));
    document.addEventListener('click', (event) => {
      if (!holder.contains(event.target)) set(false);
    });
    holder.addEventListener('keydown', (event) => {
      if (event.key === 'Escape') {
        set(false);
        button.focus();
      }
    });
  }
})();

// 2. The folding rows of a passport tab (long texts) all open on paper, and close again afterwards.
(() => {
  let opened = [];
  window.addEventListener('beforeprint', () => {
    opened = [...document.querySelectorAll('details.bp-fold-row:not([open])')];
    opened.forEach((row) => { row.open = true; });
  });
  window.addEventListener('afterprint', () => {
    opened.forEach((row) => { row.open = false; });
    opened = [];
  });
})();
