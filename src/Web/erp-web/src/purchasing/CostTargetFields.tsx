import { savedOption, withSaved } from '../components/savedOption';
import { t, type TextKey } from '../i18n';
import { useCostTargets } from './catalogApi';

/** Centrul de cost și proiectul unei reguli de potrivire (A1 3.5); valorile salvate, cu codul lor, rămân în listă și după ce nu mai sunt active. */
export interface CostTarget {
  readonly costCenterId: number | null;
  readonly costCenterCode?: string | null;
  readonly projectId: number | null;
  readonly projectCode?: string | null;
}

/** Listele centrelor de cost și ale proiectelor valabile azi, pentru o regulă pe denumire: ce se alege trece pe liniile potrivite de ea și de acolo pe factură. */
export function CostTargetFields({
  value,
  saved,
  onChange,
}: {
  readonly value: CostTarget;
  readonly saved?: CostTarget | undefined;
  readonly onChange: (patch: { costCenterId: number | null } | { projectId: number | null }) => void;
}) {
  const targets = useCostTargets();
  const select = (label: TextKey, type: string, id: number | null, kept: ReturnType<typeof savedOption>, change: (id: number | null) => void) => (
    <label>
      {t(label)}
      <select className="cell-input" value={id ?? ''} onChange={(e) => change(e.target.value === '' ? null : Number(e.target.value))}>
        <option value="">{t('common.none')}</option>
        {withSaved(
          (targets.data ?? []).filter((x) => x.dimensionType === type).map((x) => ({ id: x.id, label: `${x.code} · ${x.name}` })),
          kept,
        ).map((x) => (
          <option key={x.id} value={x.id}>
            {x.label}
          </option>
        ))}
      </select>
    </label>
  );
  return (
    <>
      {select('purch.cat.rule.costCenter', 'COST_CENTER', value.costCenterId, savedOption(saved?.costCenterId, saved?.costCenterCode), (costCenterId) =>
        onChange({ costCenterId }),
      )}
      {select('purch.cat.rule.project', 'PROJECT', value.projectId, savedOption(saved?.projectId, saved?.projectCode), (projectId) => onChange({ projectId }))}
    </>
  );
}
