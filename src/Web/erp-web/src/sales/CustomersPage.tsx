import { useLayoutEffect, useRef, useState, useSyncExternalStore } from 'react';
import { useCurrentUser } from '../api/session';
import { LoadError } from '../components/LoadError';
import { unsavedChanges } from '../components/UnsavedChanges';
import { PartnerPicker } from '../inventory/LotPickers';
import { t } from '../i18n';
import { CustomerTermsPanel } from './CustomerTermsPanel';
import { errorText, fold, moneyText, useCustomers, useFormerCreditLimits } from './salesApi';

/** Vânzări › Clienți (02.03, V1 3.1; macheta v1-03): clienții cu condiții în firmă, vizibili după portofoliu (V1 3.7), și fișa lor de vânzări. */
export function CustomersPage() {
  const user = useCurrentUser();
  const [onlyBlocked, setOnlyBlocked] = useState(false);
  const [search, setSearch] = useState('');
  const [picked, setPicked] = useState<{ id: number; name: string } | undefined>();
  // La „Rămân” câmpul de căutare se recreează, ca să nu arate un client care nu s-a deschis.
  const [pickerRevision, setPickerRevision] = useState(0);
  const customers = useCustomers(onlyBlocked);
  const term = fold(search.trim());
  const rows = (customers.data ?? []).filter((c) => term === '' || fold(`${c.partnerName} ${c.partnerCode} ${c.fiscalCode ?? ''}`).includes(term));
  // Clientul deschis implicit e primul din listă, ținut minte: rămâne deschis cât e în listă (o salvare sau o reîncărcare care
  // aduce alt client pe primul rând nu mută fișa, UI-12) și, cât fișa are modificări nesalvate, chiar dacă iese din listă (UI-18).
  const hasChanges = useSyncExternalStore(unsavedChanges.subscribe, unsavedChanges.any);
  const firstId = rows[0]?.partnerId;
  const firstName = rows[0]?.partnerName;
  const first = firstId === undefined || firstName === undefined ? undefined : { id: firstId, name: firstName };
  const [implicit, setImplicit] = useState<{ id: number; name: string } | undefined>();
  const implicitRow = implicit === undefined ? undefined : rows.find((c) => c.partnerId === implicit.id);
  const noneOpen = implicit === undefined;
  const follow = picked === undefined && implicitRow === undefined && firstId !== implicit?.id;
  // Într-un efect de așezare (mutarea se vede în același cadru, UI-12), nu la randare: efectul formularului (care își anunță modificările) rulează înaintea acestuia, deci prima tastă
  // sosită în aceeași randare cu lista reîncărcată e văzută aici. Garda e citită direct, nu din randare, din același motiv.
  // UI-19, excepție: starea se schimbă într-un efect fiindcă garda e un depozit din afara React, scris de formulare în efectele lor.
  const asking = useRef<object | undefined>(undefined);
  useLayoutEffect(() => {
    // Fără fișă deschisă nu e nimic de pierdut; altfel fișa se mută numai fără modificări nesalvate.
    if (follow && asking.current === undefined && (noneOpen || !unsavedChanges.any())) {
      setImplicit(firstId === undefined || firstName === undefined ? undefined : { id: firstId, name: firstName });
    } else if (follow && implicit !== undefined && unsavedChanges.any()) {
      // Ca in useGuardedSelection: fisa cu modificari nesalvate, iesita din lista, ramane aleasa si dupa salvare.
      // eslint-disable-next-line react-hooks/set-state-in-effect -- UI-19, exceptie: garda se poate citi numai dupa efectele formularelor
      setPicked(implicit);
    }
  }, [follow, noneOpen, hasChanges, firstId, firstName, implicit]);
  // Cât nu e nimic deschis, primul client se arată din prima randare, fără un cadru gol (UI-12).
  const current = picked ?? (implicit === undefined ? first : implicitRow === undefined ? implicit : { id: implicit.id, name: implicitRow.partnerName });

  /** UI-18: alt client înlocuiește fișa deschisă, deci condițiile nesalvate se pierd numai cu acordul utilizatorului. */
  const pick = async (next: { id: number; name: string }) => {
    if (next.id !== current?.id) {
      // Cât întrebarea așteaptă răspuns, fișa nu se mută: la „Renunț” se deschide direct clientul ales.
      const question = {};
      asking.current = question;
      const discard = await unsavedChanges.confirmDiscard();
      // O întrebare mai nouă rămâne în așteptare: numai cea de aici se închide.
      if (asking.current === question) {
        asking.current = undefined;
      }
      if (!discard) {
        setPickerRevision((r) => r + 1);
        return;
      }
    }
    setPicked(next);
  };
  /** Clientul deschis implicit (primul din listă) rămâne deschis la filtrare cât are modificări nesalvate. */
  const keepOpenCustomer = () => {
    if (picked === undefined && unsavedChanges.any()) {
      setPicked(current);
    }
  };

  return (
    <div className="page wide purchasing-page sales-panel">
      <div className="crumb">
        {t('module.Sales')} › {t('menu.salesCustomers')}
      </div>
      <div className="head">
        <div>
          <h1>{t('menu.salesCustomers')}</h1>
          <div className="sub2">{t('sales.cust.subtitle')}</div>
        </div>
      </div>
      {user.data?.permissions.includes('Sales.CustomerTerms.Manage') === true && <FormerLimits onPick={(p) => void pick(p)} />}
      <div className="split">
        <section className="card list-card" aria-label={t('menu.salesCustomers')}>
          <label className="stacked">
            {t('sales.cust.open')}
            <PartnerPicker
              key={pickerRevision}
              value={undefined}
              placeholder={t('sales.cust.openPlaceholder')}
              onChange={(p) => {
                if (p !== undefined) {
                  void pick(p);
                }
              }}
            />
          </label>
          <div className="toolbar">
            <input
              className="cell-input"
              type="search"
              value={search}
              placeholder={t('sales.cust.search')}
              aria-label={t('sales.cust.search')}
              onChange={(e) => {
                keepOpenCustomer();
                setSearch(e.target.value);
              }}
            />
            <label className="check inline">
              <input
                type="checkbox"
                checked={onlyBlocked}
                onChange={(e) => {
                  keepOpenCustomer();
                  setOnlyBlocked(e.target.checked);
                }}
              />
              {t('sales.cust.onlyBlocked')}
            </label>
          </div>
          {customers.isError && <LoadError message={errorText(customers.error)} onRetry={() => void customers.refetch()} />}
          {customers.data !== undefined && rows.length === 0 && <p className="muted">{t('sales.cust.empty')}</p>}
          {rows.length > 0 && (
            <table className="simple pick-list" aria-busy={customers.isFetching}>
              <thead>
                <tr>
                  <th scope="col">{t('sales.cust.col.customer')}</th>
                  <th scope="col" className="num">
                    {t('sales.cust.col.limit')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {rows.map((c) => (
                  <tr
                    key={c.partnerId}
                    className={c.partnerId === current?.id ? 'current' : ''}
                    onClick={() => void pick({ id: c.partnerId, name: c.partnerName })}
                  >
                    <td>
                      <button
                        type="button"
                        className="link-button"
                        aria-current={c.partnerId === current?.id}
                        onClick={(e) => {
                          // Randul are aceeasi actiune: fara oprire, confirmarea s-ar cere de doua ori.
                          e.stopPropagation();
                          void pick({ id: c.partnerId, name: c.partnerName });
                        }}
                      >
                        {c.partnerName}
                      </button>
                      {c.isBlocked && <span className="pill bad">{t('sales.cust.blocked')}</span>}
                      {c.cashOnly && <span className="pill">{t('sales.cust.cashOnly')}</span>}
                      <div className="muted small">
                        {[c.customerGroupName, c.salesAgentName, c.paymentTermDays == null ? null : t('sales.exp.days', { days: c.paymentTermDays })]
                          .filter((x) => x !== null && x !== undefined)
                          .join(' · ')}
                      </div>
                    </td>
                    <td className="num">{moneyText(c.creditLimitAmount)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          {customers.data !== undefined && <p className="muted small">{t('sales.cust.count', { count: rows.length })}</p>}
        </section>
        <section className="card">
          {current === undefined || user.data === undefined ? (
            <p className="muted">{t('sales.cust.pick')}</p>
          ) : (
            <>
              <h2>{current.name}</h2>
              <CustomerTermsPanel key={current.id} partnerId={current.id} user={user.data} />
            </>
          )}
        </section>
      </div>
    </div>
  );
}

/** Limitele de credit completate pe fisa partenerului inainte sa ramana numai cea din Vanzari (R98); se trec de mana in conditiile clientului. */
function FormerLimits({ onPick }: { readonly onPick: (customer: { id: number; name: string }) => void }) {
  const former = useFormerCreditLimits(true);
  if (former.isError) {
    return <LoadError message={errorText(former.error)} onRetry={() => void former.refetch()} />;
  }
  if (former.data === undefined || former.data.length === 0) {
    return null;
  }
  return (
    <details className="card former-limits">
      <summary>{t('sales.cust.former.title', { count: former.data.length })}</summary>
      <p className="muted small">{t('sales.cust.former.hint')}</p>
      <table className="simple compact">
        <thead>
          <tr>
            <th scope="col">{t('sales.cust.col.customer')}</th>
            <th scope="col" className="num">
              {t('sales.cust.former.limit')}
            </th>
            <th scope="col">{t('sales.cust.former.over')}</th>
          </tr>
        </thead>
        <tbody>
          {former.data.map((l) => (
            <tr key={l.partnerId}>
              <td>
                <button type="button" className="link-button" onClick={() => onPick({ id: l.partnerId, name: l.partnerName })}>
                  {l.partnerName}
                </button>
                <div className="muted small">{[l.partnerCode, l.fiscalCode].filter((x) => x != null).join(' · ')}</div>
              </td>
              <td className="num">{moneyText(l.creditLimit)}</td>
              <td>{t(l.blocksOverLimit ? 'sales.mode.2' : 'sales.mode.1')}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </details>
  );
}
