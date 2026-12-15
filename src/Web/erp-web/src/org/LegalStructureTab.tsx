import { useEffect, useMemo, useState } from 'react';
import { useForm, useWatch, type Resolver } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { z } from 'zod';
import { ErrorBanner, FieldIdPrefix, SelectField, TextField, type Option } from '../components/Field';
import { useNotifier } from '../components/Notifier';
import { useUnsavedChanges } from '../components/UnsavedChanges';
import { applyServerErrors, optionalText } from '../components/forms';
import { t } from '../i18n';
import { buildLegalStructure, percentValue, type LegalNode } from './legalStructure';
import { orgApi, orgKeys, type OrgLookups, type Shareholding } from './orgApi';
import { countryOptions } from './OrgForms';
import type { OrgTree } from './orgTree';

function LegalTree({ nodes }: { readonly nodes: readonly LegalNode[] }) {
  return (
    <ul className="legal-tree">
      {nodes.map((n) => (
        <li key={n.key}>
          <div className="legal-line">
            {n.tag !== '' && <span className="legal-tag">{n.tag}</span>} <strong>{n.name}</strong>
            {n.detail !== undefined && n.detail !== '' && <span className="muted"> — {n.detail}</span>}
          </div>
          {n.status !== undefined && <div className={n.warning ? 'legal-status warning' : 'legal-status'}>→ {n.status}</div>}
          {n.notes.map((note) => (
            <div key={note} className="legal-note muted">
              ({note})
            </div>
          ))}
          {n.children.length > 0 && <LegalTree nodes={n.children} />}
        </li>
      ))}
    </ul>
  );
}

const percent = z
  .string()
  .trim()
  .refine((v) => /^\d{1,3}([.,]\d{1,2})?$/.test(v) && Number(v.replace(',', '.')) > 0 && Number(v.replace(',', '.')) <= 100, t('validation.percent'))
  .transform((v) => v.replace(',', '.'));

const shareholdingSchema = z
  .object({
    holderKind: z.enum(['company', 'external']),
    holderCompanyId: z.number().int().nullable(),
    externalHolderName: optionalText,
    externalHolderCountryCode: optionalText,
    externalHolderFiscalCode: optionalText,
    capitalPercent: percent,
  })
  .superRefine((v, ctx) => {
    if (v.holderKind === 'company' && v.holderCompanyId === null) {
      ctx.addIssue({ code: 'custom', path: ['holderCompanyId'], message: t('common.required') });
    }
    if (v.holderKind === 'external' && v.externalHolderName === null) {
      ctx.addIssue({ code: 'custom', path: ['externalHolderName'], message: t('common.required') });
    }
    if (v.holderKind === 'external' && v.externalHolderCountryCode === null) {
      ctx.addIssue({ code: 'custom', path: ['externalHolderCountryCode'], message: t('common.required') });
    }
  });
type ShareholdingInput = z.input<typeof shareholdingSchema>;
type ShareholdingValues = z.output<typeof shareholdingSchema>;

/**
 * Structura juridica a firmei (02.01, 3.1.1): arborele etichetat (sediul social, sucursalele si punctele de lucru cu statutul fiscal,
 * filialele si participatiile) si asociatii firmei, cu participatiile lor la capital.
 */
export function LegalStructureTab({
  tree,
  lookups,
  companyId,
  canManage,
}: {
  readonly tree: OrgTree;
  readonly lookups: OrgLookups;
  readonly companyId: number;
  readonly canManage: boolean;
}) {
  const nodes = useMemo(() => buildLegalStructure(tree, companyId), [tree, companyId]);
  const holders = tree.shareholdings.filter((s) => s.heldCompanyId === companyId);
  const [selected, setSelected] = useState<Shareholding | 'new' | undefined>();
  const current = selected === 'new' ? undefined : selected;
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [error, setError] = useState<string | undefined>();
  const defaults: ShareholdingInput =
    current === undefined
      ? {
          holderKind: 'company',
          holderCompanyId: null,
          externalHolderName: null,
          externalHolderCountryCode: null,
          externalHolderFiscalCode: null,
          capitalPercent: '',
        }
      : {
          holderKind: current.holderCompanyId === null ? 'external' : 'company',
          holderCompanyId: current.holderCompanyId,
          externalHolderName: current.holderCompanyId === null ? current.holderName : null,
          externalHolderCountryCode: current.externalHolderCountryCode,
          externalHolderFiscalCode: current.externalHolderFiscalCode,
          capitalPercent: current.capitalPercent.replace('.', ','),
        };
  const form = useForm<ShareholdingInput, unknown, ShareholdingValues>({
    resolver: zodResolver(shareholdingSchema) as Resolver<ShareholdingInput, unknown, ShareholdingValues>,
    defaultValues: defaults,
  });
  useEffect(() => form.reset(defaults), [selected]); // eslint-disable-line react-hooks/exhaustive-deps
  const guard = useUnsavedChanges(selected !== undefined && form.formState.isDirty);
  const holderKind = useWatch({ control: form.control, name: 'holderKind' });
  const kindOptions: Option[] = [
    { value: 'company', text: t('shareholding.holderKind.company') },
    { value: 'external', text: t('shareholding.holderKind.external') },
  ];
  const companyOptions: Option[] = tree.companies.filter((c) => c.id !== companyId).map((c) => ({ value: String(c.id), text: c.name }));

  const refresh = () => queryClient.invalidateQueries({ queryKey: orgKeys.tree });
  const submit = form.handleSubmit(
    async (v) => {
      setError(undefined);
      const external = v.holderKind === 'external';
      try {
        await orgApi.saveShareholding({
          id: current?.id ?? null,
          heldCompanyId: companyId,
          holderCompanyId: external ? null : v.holderCompanyId,
          externalHolderName: external ? v.externalHolderName : null,
          externalHolderCountryCode: external ? v.externalHolderCountryCode : null,
          externalHolderFiscalCode: external ? v.externalHolderFiscalCode : null,
          capitalPercent: v.capitalPercent,
          rowVersion: current?.rowVersion ?? null,
        });
        form.reset(form.getValues());
        guard.markClean();
        await refresh();
        notify(t('common.saved'));
        setSelected(undefined);
      } catch (e) {
        const message = applyServerErrors(e, form.setError, Object.keys(defaults));
        setError(message);
        notify(message ?? t('common.notSaved'), 'error');
      }
    },
    () => notify(t('common.notSaved'), 'error'),
  );

  const remove = async (s: Shareholding) => {
    if (!window.confirm(t('shareholding.deleteConfirm', { holder: s.holderName }))) {
      return;
    }
    try {
      await orgApi.deleteShareholding(companyId, s.id, s.rowVersion);
      await refresh();
      notify(t('common.saved'));
      setSelected(undefined);
    } catch (e) {
      notify(applyServerErrors(e, () => undefined, []) ?? t('common.notSaved'), 'error');
    }
  };

  return (
    <div className="tab-body">
      <p className="muted">{t('legal.intro')}</p>
      <LegalTree nodes={nodes} />

      <h3>{t('shareholding.title')}</h3>
      <div className="toolbar">
        {canManage && (
          <button type="button" className="btn ghost" onClick={() => setSelected('new')}>
            {t('shareholding.add')}
          </button>
        )}
      </div>
      {holders.length === 0 ? (
        <p className="muted">{t('shareholding.empty')}</p>
      ) : (
        <table className="simple">
          <thead>
            <tr>
              <th>{t('shareholding.holder')}</th>
              <th>{t('shareholding.percent')}</th>
              <th>{t('branch.kind')}</th>
              {canManage && <th aria-label={t('common.actions')} />}
            </tr>
          </thead>
          <tbody>
            {holders.map((s) => (
              <tr key={s.id}>
                <td>
                  {s.holderCompanyId === null ? `${t('legal.tag.outside')} ` : ''}
                  {s.holderName}
                  {s.externalHolderCountryCode === null ? '' : ` (${s.externalHolderCountryCode})`}
                </td>
                <td className="num">{percentValue(s).toLocaleString('ro-RO', { minimumFractionDigits: 2 })}%</td>
                <td>{s.holderCompanyId !== null && percentValue(s) > 50 ? t('shareholding.kind.subsidiary') : t('shareholding.kind.participation')}</td>
                {canManage && (
                  <td className="actions">
                    <button type="button" className="btn ghost" onClick={() => setSelected(s)}>
                      {t('common.edit')}
                    </button>
                    <button type="button" className="btn ghost" onClick={() => void remove(s)}>
                      {t('common.delete')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {selected !== undefined && (
        <FieldIdPrefix.Provider value="share">
          <form className="subform" noValidate onSubmit={(e) => void submit(e)} aria-label={t('shareholding.edit')}>
            <ErrorBanner message={error} />
            <div className="grid g3">
              <SelectField control={form.control} name="holderKind" label={t('shareholding.holderKind')} options={kindOptions} />
              {holderKind === 'company' ? (
                <SelectField
                  control={form.control}
                  name="holderCompanyId"
                  label={t('shareholding.holderCompany')}
                  options={companyOptions}
                  numeric
                  className="span2"
                />
              ) : (
                <>
                  <TextField control={form.control} name="externalHolderName" label={t('shareholding.externalName')} className="span2" />
                  <SelectField control={form.control} name="externalHolderCountryCode" label={t('field.country')} options={countryOptions(lookups)} />
                  <TextField control={form.control} name="externalHolderFiscalCode" label={t('shareholding.externalFiscalCode')} upper />
                </>
              )}
              <TextField control={form.control} name="capitalPercent" label={t('shareholding.percent')} />
            </div>
            <div className="actions end">
              <button type="button" className="btn ghost" onClick={() => setSelected(undefined)}>
                {t('common.cancel')}
              </button>
              <button type="submit" className="btn primary" disabled={form.formState.isSubmitting}>
                {t('common.save')}
              </button>
            </div>
          </form>
        </FieldIdPrefix.Provider>
      )}
    </div>
  );
}
