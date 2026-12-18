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

// 3. A passport tab scrolls to its content when a reader picks it (decision 145): by a click, a tap or the keyboard, the tab
// row comes to sit near the top of the screen, below a header that stays in place, so the content is in view; a page
// scrolled past a short tab scrolls back up to it. Not on the first load (a link to a tab scrolls on its own), and without
// the smooth glide for readers who ask for less motion.
// The script sits in the battery card, above the tabs: it waits for the page to be read.
const bpTabScroll = () => {
  const row = document.querySelector('#passport-tabs');
  if (!row) return;
  let asked = 0;
  const note = () => { asked = Date.now(); };
  // Bootstrap shows the tab before a click bubbles up to the row, so the reader's press is noted on the way down
  // (capture): the pointer goes down, or a key is pressed, before the tab is shown.
  row.addEventListener('pointerdown', note, true);
  row.addEventListener('keydown', (event) => {
    if (['Enter', ' ', 'ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) note();
  }, true);
  const headerBottom = () => {
    let bottom = 0;
    for (const bar of document.querySelectorAll('body > header, .navbar, .bp-topbar')) {
      const place = getComputedStyle(bar).position;
      if (place === 'sticky' || place === 'fixed') bottom = Math.max(bottom, bar.getBoundingClientRect().bottom);
    }
    return Math.max(0, bottom);
  };
  row.addEventListener('shown.bs.tab', () => {
    if (Date.now() - asked > 1500) return; // shown by the page itself, not by the reader
    asked = 0;
    const gap = headerBottom() + 12;
    const top = row.getBoundingClientRect().top;
    if (top >= gap && top <= gap + 48) return; // already where it should be
    const still = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    window.scrollTo({ top: Math.max(0, window.scrollY + top - gap), behavior: still ? 'instant' : 'smooth' });
  });
};
if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', bpTabScroll);
else bpTabScroll();
