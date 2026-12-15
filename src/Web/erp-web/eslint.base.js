// Partea comuna a celor doua configurari ESLint (UI-01): regulile fara informatii de tip.
// eslint.config.js adauga regulile cu tipuri (lint, pre-commit, revizuire, CI); eslint.fast.config.js ramane fara ele (hook-ul de dupa editare).
import js from '@eslint/js';
import globals from 'globals';
import reactHooks from 'eslint-plugin-react-hooks';
import tseslint from 'typescript-eslint';

export const ignores = { ignores: ['node_modules', 'test-results', 'playwright-report', 'src/api/schema.d.ts'] };

export const base = {
  files: ['**/*.{ts,tsx}'],
  extends: [js.configs.recommended, ...tseslint.configs.strict],
  languageOptions: { ecmaVersion: 2023, globals: { ...globals.browser, ...globals.node } },
  plugins: { 'react-hooks': reactHooks },
  rules: {
    ...reactHooks.configs.recommended.rules,
    '@typescript-eslint/no-explicit-any': 'error',
    // `this: void` marcheaza metodele care se pot desprinde de obiect (unbound-method), de exemplu cele date lui useSyncExternalStore.
    '@typescript-eslint/no-invalid-void-type': ['error', { allowAsThisParameter: true }],
  },
};
