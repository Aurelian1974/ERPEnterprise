import { savedOption, withSaved } from '../components/savedOption';
import { t } from '../i18n';
import { useCostTargets } from './catalogApi';

/** Centrul de cost și proiectul unei reguli de potrivire (A1 3.5); valorile salvate, cu codul lor, rămân în listă și după ce nu mai sunt active. */
export interface CostTarget {
  readonly costCenterId: number | null;
  readonly costCenterCode?: string | null;
  readonly projectId: number | null;
  readonly projectCode?: string | null;
}

/** Lista centrelor de cost sau a proiectelor valabile azi; cel salvat rămâne în ea și după ce nu mai e activ. */
export function CostTargetSelect({
  kind,
  value,
  saved,
  label,
  onChange,
}: {
  readonly kind: 'COST_CENTER' | 'PROJECT';
  readonly value: number | null;
  readonly saved: ReturnType<typeof savedOption>;
  /** Numele câmpului, acolo unde nu are o etichetă lângă el (liniile facturii). */
  readonly label?: string | undefined;
  readonly onChange: (id: number | null) => void;
}) {
  const targets = useCostTargets();
  return (
    <select className="cell-input" aria-label={label} value={value ?? ''} onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}>
      <option value="">{label === undefined ? t('common.none') : `— ${label} —`}</option>
      {withSaved(
        (targets.data ?? []).filter((x) => x.dimensionType === kind).map((x) => ({ id: x.id, label: `${x.code} · ${x.name}` })),
        saved,
      ).map((x) => (
        <option key={x.id} value={x.id}>
          {x.label}
        </option>
      ))}
    </select>
  );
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
  return (
    <>
      <label>
        {t('purch.cat.rule.costCenter')}
        <CostTargetSelect
          kind="COST_CENTER"
          value={value.costCenterId}
          saved={savedOption(saved?.costCenterId, saved?.costCenterCode)}
          onChange={(costCenterId) => onChange({ costCenterId })}
        />
      </label>
      <label>
        {t('purch.cat.rule.project')}
        <CostTargetSelect
          kind="PROJECT"
          value={value.projectId}
          saved={savedOption(saved?.projectId, saved?.projectCode)}
          onChange={(projectId) => onChange({ projectId })}
        />
      </label>
    </>
  );
}
