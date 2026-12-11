import { t } from '../i18n';
import { dateText } from '../sales/salesApi';
import { useRunningCounts } from './countApi';

/** Avertismentul pe bonul de mișcare și pe transferul de obiecte de inventar (02.15 M7 regula 3, decizia 4): mișcarea nu e blocată. */
export function RunningCountWarning({ locationIds }: { readonly locationIds: readonly (number | null | undefined)[] }) {
  const running = useRunningCounts(locationIds.filter((l): l is number => typeof l === 'number'));
  if (running.data === undefined || running.data.length === 0) return null;
  return (
    <div className="banner warn" role="status">
      {running.data.map((c) => t('fa.inv.runningWarning', { number: c.number, date: dateText(c.countDate) })).join(' ')}
    </div>
  );
}
