// Deschiderea linkului de resetare (R229: in fisier, nu in pagina).
(function () {
    // Tokenul e dupa #, deci nu a ajuns la server: se scoate din adresa si din istoric, apoi se trimite prin POST.
    var link = new URLSearchParams(location.hash.slice(1));
    if (!link.get('s') || !link.get('t')) {
        history.replaceState(null, '', location.pathname);
        document.getElementById('invalid').hidden = false;
        return;
    }
    // Deschisa de pe alt site (webmail), pagina vine fara cookie-ul sesiunii (SameSite=Strict), iar tokenul antiforgery nu s-ar
    // potrivi cu POST-ul, care il trimite. Se reincarca o data, de pe acelasi site.
    if (location.search !== '?open=1') {
        location.replace(location.pathname + '?open=1' + location.hash);
        return;
    }
    history.replaceState(null, '', location.pathname);
    var form = document.getElementById('open');
    form.elements.s.value = link.get('s');
    form.elements.t.value = link.get('t');
    form.submit();
})();
