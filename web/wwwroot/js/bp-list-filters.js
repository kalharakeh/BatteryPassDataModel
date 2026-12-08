// The list filters apply at once (finding U10). Without JavaScript the Search button sends them.
document.querySelectorAll('form[data-list-filters] select').forEach((select) => {
    select.addEventListener('change', () => select.form.requestSubmit());
});
