import { z } from 'zod';
import { t } from '.';

/** „1 caracter”, „5 caractere”, „20 de caractere” (pluralul românesc: „de” de la 20, cu excepția terminațiilor 01–19). */
export function characters(count: number): string {
  if (count === 1) {
    return `1 ${t('validation.character')}`;
  }
  const rest = count % 100;
  return rest >= 1 && rest <= 19 ? `${count} ${t('validation.characters')}` : `${count} ${t('validation.ofCharacters')}`;
}

/**
 * Mesajele implicite ale validării (zod), în română: se folosesc doar unde schema nu dă mesajul ei. Fără ele, o limită ca `.max(100)`
 * fără text arăta mesajul englezesc al bibliotecii.
 */
export function romanianIssue(issue: z.core.$ZodRawIssue): string | undefined {
  const isString = 'origin' in issue && issue.origin === 'string';
  const isNumber = 'origin' in issue && issue.origin === 'number';
  switch (issue.code) {
    case 'too_big':
      if (isString) return t('validation.tooLong', { max: characters(Number(issue.maximum)) });
      if (isNumber) return t('validation.max', { max: Number(issue.maximum) });
      return undefined;
    case 'too_small':
      if (isString) return Number(issue.minimum) <= 1 ? t('common.required') : t('validation.tooShort', { min: characters(Number(issue.minimum)) });
      if (isNumber) return t('validation.min', { min: Number(issue.minimum) });
      return undefined;
    case 'invalid_type':
      return issue.input === undefined || issue.input === null || (typeof issue.input === 'number' && Number.isNaN(issue.input))
        ? t('common.required')
        : t('validation.invalid');
    case 'invalid_format':
      return t('validation.invalid');
    default:
      return undefined;
  }
}

// Fără `jitless`, zod încearcă la prima schemă un `new Function`, oprit de politica de conținut a serverului (R229); validarea e aceeași.
z.config({ customError: romanianIssue, jitless: true });
