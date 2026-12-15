// Regulile fara informatii de tip, pentru hook-ul Claude Code de dupa editare (.claude/hooks/eslint-edited-file.mjs): un fisier in circa 2 secunde.
// Regulile cu tipuri (eslint.config.js) se verifica la commit, la revizuirea pasului si in CI.
import tseslint from 'typescript-eslint';
import { base, ignores } from './eslint.base.js';

export default tseslint.config(ignores, base);
