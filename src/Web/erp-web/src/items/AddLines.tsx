import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Grid3x3 } from 'lucide-react';
import { useOutletContext } from 'react-router';
import { errorMessage } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { unsavedChanges } from '../components/UnsavedChanges';
import { PENDING_ENTRY } from '../components/useErrorStop';
import { t } from '../i18n';
import { SearchPicker } from '../inventory/LotPickers';
import type { GridLine } from './gridLines';
import { findModels, useItem, useItemLookups } from './itemApi';
import { VariantGrid } from './VariantGrid';

/**
 * Butoanele de adăugare ale liniilor unui document (`children`), cu introducerea pe grilă (Nucleu 3.3.1, regula 15): se alege modelul, se scriu
 * cantitățile, iar fiecare celulă completată devine o linie. După adăugare panoul rămâne deschis, pentru modelul următor. Fără `onGrid` (linii care
 * nu sunt variante) sau fără dreptul de a vedea articolele rămân numai butoanele.
 */
export function AddLines({ children, onGrid }: { readonly children: ReactNode; readonly onGrid?: ((lines: readonly GridLine[]) => void) | undefined }) {
  const canSee = useOutletContext<CurrentUser>().permissions.includes('Core.Item.View');
  const [open, setOpen] = useState(false);
  const button = useRef<HTMLButtonElement>(null);
  const wasOpen = useRef(false);
  useEffect(() => {
    if (!open && wasOpen.current) {
      button.current?.focus();
    }
    wasOpen.current = open;
  }, [open]);
  return (
    <div className="line-adders">
      {children}
      {onGrid !== undefined && canSee && (
        <button ref={button} type="button" className="btn ghost add-line" aria-expanded={open} disabled={open} onClick={() => setOpen(true)}>
          <Grid3x3 size={16} aria-hidden="true" /> {t('variant.addByGrid')}
        </button>
      )}
      {onGrid !== undefined && open && <GridEntry onAdd={onGrid} onClose={() => setOpen(false)} />}
    </div>
  );
}

function GridEntry({ onAdd, onClose }: { readonly onAdd: (lines: readonly GridLine[]) => void; readonly onClose: () => void }) {
  const { notify } = useNotifier();
  const [model, setModel] = useState<{ readonly id: number; readonly label: string } | undefined>();
  const item = useItem(model?.id);
  const lookups = useItemLookups();
  const panel = useRef<HTMLElement>(null);
  useEffect(() => panel.current?.focus(), []);
  // Liniile vin după răspunsurile serverului: se adaugă la documentul de atunci, nu la cel din clipa apăsării.
  const add = useRef(onAdd);
  useEffect(() => {
    add.current = onAdd;
  });
  const uom = lookups.data?.units.find((u) => u.id === item.data?.baseUomId)?.code;
  // Fără nomenclatorul UM nu s-ar vedea în ce unitate se scrie: grila așteaptă și articolul, și unitățile.
  const missing = [item, lookups].filter((query) => query.data === undefined);
  const failed = missing.find((query) => query.isError);
  return (
    <section ref={panel} className="grid-entry" tabIndex={-1} aria-label={t('variant.gridEntry')}>
      <div className="actions">
        <SearchPicker
          selected={model}
          find={findModels}
          placeholder={t('variant.chooseModel')}
          className="variant-picker"
          width="420px"
          popupWidth="640px"
          onPick={(picked) =>
            unsavedChanges.whenDiscarded(() => setModel(picked === undefined ? undefined : { id: Number(picked.value), label: picked.text }), PENDING_ENTRY)
          }
        />
        <span className="spacer" />
        <button type="button" className="btn ghost" onClick={onClose}>
          {t('common.close')}
        </button>
      </div>
      {model !== undefined && failed !== undefined && (
        <LoadError message={errorMessage(failed.error)} onRetry={() => missing.forEach((query) => void query.refetch())} />
      )}
      {model !== undefined && failed === undefined && missing.length > 0 && (
        <p className="muted" role="status">
          {t('app.loading')}
        </p>
      )}
      {model !== undefined && item.data !== undefined && lookups.data !== undefined && (
        <>
          <p className="muted small">{t('variant.inBaseUom', { uom: uom ?? t('common.none') })}</p>
          <VariantGrid
            key={model.id}
            itemId={model.id}
            onApply={(lines) => {
              const uomId = item.data.baseUomId;
              add.current(lines.map((l) => ({ itemVariantId: l.variantId, itemId: model.id, variantLabel: l.label, uomId, qty: l.quantity })));
              setModel(undefined);
              notify(t('variant.added', { count: lines.length }));
            }}
          />
        </>
      )}
    </section>
  );
}
