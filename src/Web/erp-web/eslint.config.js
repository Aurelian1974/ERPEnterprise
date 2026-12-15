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
// `strict-type-checked` (varianta V2, Docs/arhitectura/bune-practici/RAPORT-MASURARE-ESLINT.md).
export default tseslint.config(ignores, base, {
  files: ['**/*.{ts,tsx}'],
  extends: [typeChecked],
  languageOptions: { parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname } },
  rules: {
    '@typescript-eslint/no-deprecated': 'error',
    '@typescript-eslint/no-unnecessary-boolean-literal-compare': 'error',
    '@typescript-eslint/no-unnecessary-template-expression': 'error',
    '@typescript-eslint/no-unnecessary-type-conversion': 'error',
  },
});
