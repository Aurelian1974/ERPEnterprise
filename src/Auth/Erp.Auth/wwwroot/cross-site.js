// Pagina deschisa de pe alt site se reincarca de pe acelasi site (R134); partea de dupa # ar face din reincarcare o simpla derulare,
// de aceea adresa primeste si open=1 (R229: in fisier, nu in pagina).
(function () {
    var h = location.hash;
    location.replace(h ? location.pathname + location.search + (location.search ? '&' : '?') + 'open=1' + h : location.href);
})();
