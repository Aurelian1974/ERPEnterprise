import tseslint from 'typescript-eslint';
import { base, ignores } from './eslint.base.js';

// Configurarea completa (UI-01): `strict` plus regulile cu informatii de tip din `recommended-type-checked` si patru reguli din
// `strict-type-checked` (varianta V2, Docs/arhitectura/bune-practici/RAPORT-MASURARE-ESLINT.md).
export default tseslint.config(ignores, base, {
  files: ['**/*.{ts,tsx}'],
  // Numai regulile setului: primele doua elemente (parserul si dezactivarile eslint:recommended) sunt deja in `strict`.
  extends: [tseslint.configs.recommendedTypeChecked.at(-1)],
  languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
  rules: {
    '@typescript-eslint/no-deprecated': 'error',
    '@typescript-eslint/no-unnecessary-boolean-literal-compare': 'error',
    '@typescript-eslint/no-unnecessary-template-expression': 'error',
    '@typescript-eslint/no-unnecessary-type-conversion': 'error',
  },
});
