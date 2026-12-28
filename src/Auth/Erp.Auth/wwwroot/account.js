// Scriptul comun al paginilor /account/*. In fisier, nu in pagina: politica de continut interzice scripturile din pagina (R229).
document.querySelectorAll('[data-toggle-password]').forEach(function (button) {
    button.addEventListener('click', function () {
        var input = document.getElementById(button.getAttribute('data-toggle-password'));
        var show = input.type === 'password';
        input.type = show ? 'text' : 'password';
        button.textContent = show ? button.getAttribute('data-hide') : button.getAttribute('data-show');
    });
});
// Caps Lock aprins: avertisment la camp de parola, ca o incercare greșită sa nu se consume degeaba.
document.querySelectorAll('[data-caps-for]').forEach(function (warning) {
    var input = document.getElementById(warning.getAttribute('data-caps-for'));
    if (!input) { return; }
    var update = function (event) {
        if (typeof event.getModifierState !== 'function') { return; }
        warning.classList.toggle('on', event.getModifierState('CapsLock'));
    };
    input.addEventListener('keydown', update);
    input.addEventListener('keyup', update);
    input.addEventListener('blur', function () { warning.classList.remove('on'); });
});
// Trimitere o singura data: un dublu clic consuma doua din cele 5 incercari permise.
document.querySelectorAll('form[data-single-submit]').forEach(function (form) {
    form.addEventListener('submit', function () {
        var button = form.querySelector('button[type=submit]');
        if (!button) { return; }
        button.disabled = true;
        var busy = button.getAttribute('data-busy');
        if (busy) { button.textContent = busy; }
    });
});
