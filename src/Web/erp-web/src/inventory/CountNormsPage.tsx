import { useState } from 'react';
import { useNotifier } from '../components/Notifier';
import { DateInput } from '../components/DateInput';
import { t } from '../i18n';
import { isoToRo } from '../partners/partnerModel';
import { countKeys, countsApi, useConfusableGroups, useItemGroups, useShrinkageNorms } from './countsApi';
import { quantityForApi } from './inventoryApi';
import { VariantPicker } from './LotPickers';
import { qtyToRo } from './lotsApi';
import { LoadError } from '../components/LoadError';
import { todayIso } from '../format/date';
import { useDraftGuard } from '../components/useDraftGuard';
import { useToastAction } from '../components/useServerAction';
import { useStockRights } from './stockRights';

const today = (): string => todayIso();

/**
 * Stocuri › Inventar › Norme de perisabilitate si grupe de confuzie (02.05, S6 3.5, 3.6): normele pe articol sau grupa (procentul, baza, temeiul,
 * valabilitatea) si grupele de sortimente confundabile aprobate prin decizie. Modificarea cere Inv.Count.Norms.
 */
export function CountNormsPage() {
  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.countSection')} › {t('menu.countNorms')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.countNorms')}</h1>
          <div className="sub2">{t('inv.norms.subtitle')}</div>
        </div>
      </div>
      <div className="split partners">
        <section className="card">
          <Norms />
        </section>
        <section className="card">
          <Groups />
        </section>
      </div>
    </div>
  );
}

function Norms() {
  const { run } = useToastAction(countKeys.norms);
  const canEdit = useStockRights()('Count.Norms');
  const { notify } = useNotifier();
  const norms = useShrinkageNorms();
  const lookups = useItemGroups();
  const [group, setGroup] = useState<number | undefined>();
  const [variant, setVariant] = useState<{ id: number; label: string; itemId?: number } | undefined>();
  const [kind, setKind] = useState('');
  const [percent, setPercent] = useState('');
  const [base, setBase] = useState(1);
  const [legal, setLegal] = useState('');
  const [from, setFrom] = useState(today());
  const guard = useDraftGuard([group, variant?.id, kind, percent, base, legal, from]);
  const ready = (group !== undefined) !== (variant !== undefined) && quantityForApi(percent) !== null && from !== '';

  const save = async () => {
    const itemId = variant?.itemId ?? null;
    if (variant !== undefined && itemId === null) {
      notify(t('inv.norms.itemNotFound'), 'error');
      return;
    }
    await run(
      () =>
        countsApi.saveNorm({
          id: null,
          itemGroupId: group ?? null,
          itemId,
          warehouseKind: kind === '' ? null : Number(kind),
          percent: quantityForApi(percent) ?? '0',
          base,
          legalReference: legal.trim() === '' ? null : legal.trim(),
          validFrom: from,
          validTo: null,
          rowVersion: null,
        }),
      'inv.norms.saved',
      () => {
        setPercent('');
        setLegal('');
        guard.markClean();
      },
    );
  };

  return (
    <div className="node-form">
      <h2 className="form-title">{t('inv.norms.title')}</h2>
      {norms.isError && <LoadError message={norms.error.message} onRetry={() => void norms.refetch()} />}
      <table className="inline-table">
        <thead>
          <tr>
            <th scope="col">{t('inv.norms.target')}</th>
            <th scope="col" className="num">
              {t('inv.norms.percent')}
            </th>
            <th scope="col">{t('inv.norms.base')}</th>
            <th scope="col">{t('inv.norms.legal')}</th>
            <th scope="col">{t('inv.norms.valid')}</th>
          </tr>
        </thead>
        <tbody>
          {(norms.data ?? []).map((n) => (
            <tr key={n.id}>
              <td>
                {n.itemCode == null ? `${t('inv.norms.group')} ${n.itemGroupName ?? ''}` : `${n.itemCode} · ${n.itemName ?? ''}`}
                {n.warehouseKind != null && <div className="muted small">{t(n.warehouseKind === 1 ? 'inv.norms.depot' : 'inv.norms.shop')}</div>}
              </td>
              <td className="num">{`${qtyToRo(n.percent)}%`}</td>
              <td>{t(n.base === 1 ? 'inv.norms.baseOutflows' : 'inv.norms.baseAverage')}</td>
              <td>{n.legalReference ?? '—'}</td>
              <td>{`${isoToRo(n.validFrom)}${n.validTo == null ? '' : ` – ${isoToRo(n.validTo)}`}`}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {canEdit && (
        <>
          <h3>{t('inv.norms.new')}</h3>
          {lookups.isError && lookups.data === undefined && <LoadError message={lookups.error.message} onRetry={() => void lookups.refetch()} />}
          <div className="form-grid">
            <select
              className="chip"
              aria-label={t('inv.norms.group')}
              value={group ?? ''}
              disabled={variant !== undefined}
              onChange={(e) => setGroup(e.target.value === '' ? undefined : Number(e.target.value))}
            >
              <option value="">{t('inv.norms.chooseGroup')}</option>
              {(lookups.data?.groups ?? []).map((g) => (
                <option key={g.id} value={g.id}>
                  {g.name}
                </option>
              ))}
            </select>
            {group === undefined && <VariantPicker value={variant} onChange={setVariant} />}
            <select className="chip" aria-label={t('inv.norms.warehouseKind')} value={kind} onChange={(e) => setKind(e.target.value)}>
              <option value="">{t('inv.norms.anyWarehouse')}</option>
              <option value="1">{t('inv.norms.depot')}</option>
              <option value="2">{t('inv.norms.shop')}</option>
            </select>
            <input
              className="cell-input num"
              placeholder={t('inv.norms.percent')}
              aria-label={t('inv.norms.percent')}
              value={percent}
              onChange={(e) => setPercent(e.target.value)}
            />
            <select className="chip" aria-label={t('inv.norms.base')} value={base} onChange={(e) => setBase(Number(e.target.value))}>
              <option value={1}>{t('inv.norms.baseOutflows')}</option>
              <option value={2}>{t('inv.norms.baseAverage')}</option>
            </select>
            <input
              className="cell-input"
              placeholder={t('inv.norms.legal')}
              aria-label={t('inv.norms.legal')}
              value={legal}
              onChange={(e) => setLegal(e.target.value)}
            />
            <label className="picker">
              <span className="muted small">{t('inv.norms.validFrom')}</span>
              <DateInput value={from} onChange={setFrom} />
            </label>
            <button type="button" className="btn" disabled={!ready} onClick={() => void save()}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
    </div>
  );
}

function Groups() {
  const { run } = useToastAction(countKeys.groups);
  const canEdit = useStockRights()('Count.Norms');
  const groups = useConfusableGroups();
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [decision, setDecision] = useState('');
  const [from, setFrom] = useState(today());
  const [variants, setVariants] = useState<{ id: number; label: string }[]>([]);
  const guard = useDraftGuard([code, name, decision, from, variants.map((v) => v.id)]);
  const ready = code.trim() !== '' && name.trim() !== '' && variants.length >= 2 && from !== '';

  const save = () =>
    run(
      () =>
        countsApi.saveGroup({
          id: null,
          code: code.trim(),
          name: name.trim(),
          decisionNo: decision.trim() === '' ? null : decision.trim(),
          decisionDate: null,
          validFrom: from,
          validTo: null,
          itemVariantIds: variants.map((v) => v.id),
          rowVersion: null,
        }),
      'inv.groups.saved',
      () => {
        setCode('');
        setName('');
        setDecision('');
        setVariants([]);
        guard.markClean();
      },
    );

  return (
    <div className="node-form">
      <h2 className="form-title">{t('inv.groups.title')}</h2>
      {groups.isError && <LoadError message={groups.error.message} onRetry={() => void groups.refetch()} />}
      {(groups.data ?? []).map((g) => (
        <div key={g.id} className="banner">
          <strong>{`${g.code} · ${g.name}`}</strong>
          <div className="muted small">
            {[
              g.decisionNo == null ? null : t('inv.groups.decision', { no: g.decisionNo }),
              `${t('inv.norms.valid')} ${isoToRo(g.validFrom)}${g.validTo == null ? '' : ` – ${isoToRo(g.validTo)}`}`,
            ]
              .filter(Boolean)
              .join(' · ')}
          </div>
          <div>{g.items.map((i) => `${i.variantCode} ${i.variantName}`).join(' ↔ ')}</div>
        </div>
      ))}
      {canEdit && (
        <>
          <h3>{t('inv.groups.new')}</h3>
          <div className="form-grid">
            <input
              className="cell-input"
              placeholder={t('inv.groups.code')}
              aria-label={t('inv.groups.code')}
              value={code}
              onChange={(e) => setCode(e.target.value)}
            />
            <input
              className="cell-input"
              placeholder={t('inv.groups.name')}
              aria-label={t('inv.groups.name')}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
            <input
              className="cell-input"
              placeholder={t('inv.groups.decisionNo')}
              aria-label={t('inv.groups.decisionNo')}
              value={decision}
              onChange={(e) => setDecision(e.target.value)}
            />
            <label className="picker">
              <span className="muted small">{t('inv.norms.validFrom')}</span>
              <DateInput value={from} onChange={setFrom} />
            </label>
            {variants.map((v) => (
              <button key={v.id} type="button" className="chip on" onClick={() => setVariants(variants.filter((x) => x.id !== v.id))}>
                {v.label} ✕
              </button>
            ))}
            <VariantPicker
              value={undefined}
              onChange={(v) => {
                if (v !== undefined && !variants.some((x) => x.id === v.id)) setVariants([...variants, v]);
              }}
            />
            <button type="button" className="btn" disabled={!ready} onClick={() => void save()}>
              {t('common.save')}
            </button>
          </div>
        </>
      )}
      <div className="banner dashed">{t('inv.groups.hint')}</div>
    </div>
  );
}
