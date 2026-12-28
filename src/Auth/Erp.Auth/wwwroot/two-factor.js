// Tiparirea si descarcarea codurilor de rezerva (R229: in fisier, nu in pagina).
(function () {
    var print = document.getElementById('print-codes');
    if (print) { print.addEventListener('click', function () { window.print(); }); }
    var button = document.getElementById('download-codes');
    if (!button) { return; }
    button.addEventListener('click', function () {
        var list = document.getElementById('recovery-codes');
        var codes = Array.prototype.map.call(list.querySelectorAll('span'), function (s) { return s.textContent; });
        var blob = new Blob([list.getAttribute('data-header') + '\r\n\r\n' + codes.join('\r\n') + '\r\n'], { type: 'text/plain;charset=utf-8' });
        var link = document.createElement('a');
        link.href = URL.createObjectURL(blob);
        link.download = 'erp-coduri-rezerva.txt';
        link.click();
        // Revocarea imediată poate anula descărcarea în unele browsere.
        setTimeout(function () { URL.revokeObjectURL(link.href); }, 1000);
    });
})();
