# Bune practici · TypeScript: tipuri, lint și formatare (`UI-`)

Parte din [Bune practici](../BUNE_PRACTICI.md): nivelurile **O**/**R**, abaterile și modul de modificare sunt descrise acolo.

- Se aplică la: orice fișier `.ts` sau `.tsx` din `src/Web/erp-web`.
- Versiune țintă: TypeScript 5.9, typescript-eslint 8, Prettier
- Reguli legate: [contractul API](ApiContracts.md) (`UI-03b`), testele de interfață (`TST-10`).

Trimiteri scurte: „02.01” = [Nucleu](../../02-module-principale/01-nucleu/NUCLEU.md); „10” = [Interfață și temă vizuală](../../10-interfata-tema/INTERFATA_TEMA.md). Regulile au fost mutate pe 15.12.2026 din `FRONTEND_REACT.md`, cu textul neschimbat în „Detalii”; confruntarea cu sursele: [raportul bibliografiei React](../RAPORT-BIBLIOGRAFIE-REACT.md).

## UI-01 — TypeScript cu `strict: true`, fără `any`; ESLint și Prettier cu configurare comună
- Nivel: O
- Detalii: TypeScript cu `strict: true`; fără `any` (în loc: `unknown` și verificare). ESLint și Prettier cu configurare comună (`eslint.config.js`, `.prettierrc.json`), rulate în CI și în hook-ul pre-commit; formatarea se face cu `npm run format`, nu de mână. O regulă ESLint se dezactivează numai pe rândul următor, cu regula numită și cu motiv: `// eslint-disable-next-line <regulă> -- <motiv>`; fără dezactivări pe tot fișierul.
- Motiv: Tipurile stricte prind la compilare ce altfel apare la utilizator, iar formatarea automată scoate stilul din discuție.
- Sursă: TSESLINT-CONFIGS
- Corect: `unknown` urmat de o verificare de tip
- Greșit: `any`, `as any`, `// @ts-ignore`, `// eslint-disable-line` fără motiv
- Verificare: `npm run typecheck`, `npm run lint` și verificarea Prettier în `ci-web.yml` și hook-ul pre-commit; hook-ul ESLint pe fișierul editat; `npm run check:disable` (forma dezactivărilor ESLint) în `ci-web.yml` și hook-ul pre-commit
