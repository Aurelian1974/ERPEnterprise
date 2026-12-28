// Regulile parolei noi, bifate cat se scrie (R229: in fisier, nu in pagina).
(function () {
    var input = document.getElementById('NewPassword');
    var user = (document.querySelector('[data-user]').getAttribute('data-user') || '').toLowerCase();
    var strength = document.getElementById('strength');
    var checks = {
        length: function (p) { return p.length >= 12; },
        'case': function (p) { return /[a-z]/.test(p) && /[A-Z]/.test(p); },
        digit: function (p) { return /[0-9]/.test(p); },
        user: function (p) { return p.length > 0 && (user.length === 0 || p.toLowerCase().indexOf(user) < 0); }
    };
    input.addEventListener('input', function () {
        var p = input.value, passed = 0;
        Object.keys(checks).forEach(function (rule) {
            var ok = checks[rule](p);
            if (ok) { passed++; }
            var item = document.querySelector('[data-rule="' + rule + '"]');
            item.className = p.length === 0 ? '' : (ok ? 'y' : 'n');
        });
        document.querySelectorAll('.meter i').forEach(function (bar, i) { bar.className = i < passed ? 'on' : ''; });
        strength.textContent = p.length === 0 ? '' : strength.getAttribute(passed === 4 ? 'data-strong' : passed >= 2 ? 'data-medium' : 'data-weak');
    });
})();
