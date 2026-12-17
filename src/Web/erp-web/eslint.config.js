import tseslint from 'typescript-eslint';
import { base, ignores } from './eslint.base.js';

// Numai regulile setului `recommended-type-checked`: celelalte elemente ale lui (parserul si dezactivarile eslint:recommended) sunt
// deja in `strict`. Elementul se alege dupa nume, nu dupa pozitie, ca o actualizare typescript-eslint care schimba setul sa nu treaca neobservata.
const typeCheckedName = 'typescript-eslint/recommended-type-checked';
const typeChecked = tseslint.configs.recommendedTypeChecked.find((config) => config.name === typeCheckedName);
if (typeChecked === undefined) {
  throw new Error(`eslint.config.js: configurarea „${typeCheckedName}” nu mai există în typescript-eslint; verificați setul după actualizare.`);
}

// Configurarea completa (UI-01): `strict` plus regulile cu informatii de tip din `recommended-type-checked` si patru reguli din
// `strict-type-checked` (varianta V2) si regulile fara abateri din R11 (Docs/arhitectura/bune-practici/RAPORT-MASURARE-ESLINT.md, sectiunile 5 si 6).
export default tseslint.config(ignores, base, {
  files: ['**/*.{ts,tsx}'],
  extends: [typeChecked],
  languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
  rules: {
    '@typescript-eslint/no-deprecated': 'error',
    '@typescript-eslint/no-unnecessary-boolean-literal-compare': 'error',
    '@typescript-eslint/no-unnecessary-template-expression': 'error',
    '@typescript-eslint/no-unnecessary-type-conversion': 'error',
    // Din `strict-type-checked` si `stylistic-type-checked`, regulile fara nicio abatere la activare (R11, 17.12.2026). `no-unsafe-enum-assignment` si
    // `no-unsafe-class-instance-assignment` nu au nici ele abateri, dar adauga aproape doua minute la lint-ul complet.
    '@typescript-eslint/dot-notation': 'error',
    '@typescript-eslint/no-generated-empty-object-type': 'error',
    '@typescript-eslint/no-meaningless-void-operator': 'error',
    '@typescript-eslint/no-misused-spread': 'error',
    '@typescript-eslint/no-mixed-enums': 'error',
    '@typescript-eslint/no-unnecessary-type-arguments': 'error',
    '@typescript-eslint/no-unnecessary-type-parameters': 'error',
    '@typescript-eslint/no-useless-default-assignment': 'error',
    '@typescript-eslint/prefer-find': 'error',
    '@typescript-eslint/prefer-includes': 'error',
    '@typescript-eslint/prefer-reduce-type-parameter': 'error',
    '@typescript-eslint/prefer-regexp-exec': 'error',
    '@typescript-eslint/prefer-return-this-type': 'error',
    '@typescript-eslint/prefer-string-starts-ends-with': 'error',
    '@typescript-eslint/related-getter-setter-pairs': 'error',
    '@typescript-eslint/return-await': ['error', 'error-handling-correctness-only'],
    '@typescript-eslint/use-unknown-in-catch-callback-variable': 'error',
  },
});
