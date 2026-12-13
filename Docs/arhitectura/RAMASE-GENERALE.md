# Rămase generale

Punctele scoase din planurile modulelor fără să fie făcute, fiindcă așteaptă o decizie a responsabilului proiectului sau privesc mai multe module. Un punct decis se mută în planul modulului care îl face (sau se scoate de aici, cu data deciziei).

| # | Punct | Proveniență | De decis | Mutat aici |
| --- | --- | --- | --- | --- |
| G1 | Scanarea inventarului offline cu service worker: pagina „Scanare” deschisă și fără rețea (acum lucrul offline cere pagina deja încărcată), eventual și poza atașată offline, trimisă la reconectare | [Mijloace fixe, plan 5.1, E20](02-module-principale/15-mijloace-fixe/PLAN-MIJLOACE-FIXE.md); M7.2 | Paginile disponibile offline (propus: numai scanarea); biblioteca (propus: `vite-plugin-pwa`, MIT) sau service worker propriu; scanările la sesiunea expirată (propus: așteaptă reautentificarea aceluiași utilizator); pozele offline sau doar online (dacă offline: micșorate la 1.600 px JPEG, cel mult 50 pe inventar); certificatul site-ului instalat pe telefoanele comisiei (de adăugat în ghidul de instalare) | 13.12.2026 |
