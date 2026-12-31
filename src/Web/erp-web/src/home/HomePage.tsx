import { useQuery } from '@tanstack/react-query';
import { ArrowDownToLine, FileSpreadsheet, Landmark, NotebookPen, ShoppingCart, type LucideIcon } from 'lucide-react';
import { Link, useOutletContext } from 'react-router';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { CurrentUser } from '../api/session';
import { monthName } from '../finance/AccountingPeriodsPage';
import { formatLongDate } from '../format/date';
import { moduleName, t, type TextKey } from '../i18n';

const licenseWarnings: Readonly<Record<string, TextKey>> = {
  ExpiringSoon: 'license.ExpiringSoon',
  Grace: 'license.Grace',
  ReadOnly: 'license.ReadOnly',
};

/** O actiune rapida (macheta 02): apare numai cu modulul licentiat si permisiunea ecranului tinta. */
interface QuickAction {
  readonly label: TextKey;
  readonly path: string;
  readonly module: string;
  readonly permission: string;
  readonly icon: LucideIcon;
}

export const quickActions: readonly QuickAction[] = [
  { label: 'home.action.journalEntry', path: '/finante/contabilitate/note/noua', module: 'Finance', permission: 'Fin.ManualEntry.Create', icon: NotebookPen },
  { label: 'home.action.bankStatement', path: '/finante/banca/extrase', module: 'Finance', permission: 'Fin.BankStatement.Import', icon: Landmark },
  { label: 'home.action.spvInvoices', path: '/achizitii/facturi/inbox', module: 'Purchasing', permission: 'Purch.Inbox.View', icon: ArrowDownToLine },
  { label: 'home.action.purchaseOrder', path: '/achizitii/comenzi/nou', module: 'Purchasing', permission: 'Purch.Order.Manage', icon: ShoppingCart },
  { label: 'home.action.trialBalance', path: '/finante/rapoarte/balanta', module: 'Finance', permission: 'Fin.Report.TrialBalance', icon: FileSpreadsheet },
];

const PERIOD_OPEN = 1;

/** Prenumele pentru salut: primul cuvant al numelui afisat; fara nume afisat, numele de utilizator. */
export function firstName(displayName: string, userName = ''): string {
  return displayName.trim().split(/\s+/)[0] || userName;
}

/**
 * Pagina Acasa (macheta 02). Indicatorii, graficul, scadentarul, e-Factura si documentele recente din macheta vin de la modulele care le detin
 * (Finante, Vanzari, Integrari); pana atunci pagina arata salutul, perioada deschisa, avertismentul de licenta, actiunile rapide si accesul utilizatorului.
 */
export function HomePage({ now = new Date() }: { readonly now?: Date }) {
  const user = useOutletContext<CurrentUser>();
  const warning = licenseWarnings[user.licenseState];
  const allowed = (module: string, permission: string) => user.modules.includes(module) && user.permissions.includes(permission);
  const actions = quickActions.filter((a) => allowed(a.module, a.permission));
  const period = useOpenPeriod(user.companyId > 0 && allowed('Finance', 'Fin.Period.View'));
  const modules = user.modules.map(moduleName).sort((a, b) => a.localeCompare(b, 'ro'));

  return (
    <div className="page">
      <div className="crumb">{t('menu.home')}</div>
      <div className="head">
        <div>
          <h1>{t('home.greeting', { name: firstName(user.displayName, user.userName) })}</h1>
          <div className="sub2">
            {formatLongDate(now)}
            {period !== undefined && ` · ${t('home.openPeriod', { period })}`}
          </div>
        </div>
      </div>

      {warning !== undefined && (
        <div className={user.licenseState === 'ExpiringSoon' ? 'banner warn' : 'banner error'} role={user.licenseState === 'ExpiringSoon' ? 'status' : 'alert'}>
          {t(warning)}
        </div>
      )}

      <section className="card welcome" aria-labelledby="welcome-title">
        <h2 id="welcome-title">{t('home.welcomeTitle')}</h2>
        <p>{t('home.welcomeText')}</p>
      </section>

      <div className="cards">
        {actions.length > 0 && (
          <section className="card" aria-labelledby="actions-title">
            <h2 id="actions-title">{t('home.actionsTitle')}</h2>
            <ul className="quick-actions">
              {actions.map((a) => (
                <li key={a.path}>
                  <Link className="btn ghost" to={a.path}>
                    <a.icon size={16} aria-hidden="true" />
                    {t(a.label)}
                  </Link>
                </li>
              ))}
            </ul>
          </section>
        )}
        <section className="card" aria-labelledby="modules-title">
          <h2 id="modules-title">{t('home.modulesTitle')}</h2>
          {modules.length === 0 ? (
            <p className="muted">{t('home.noModules')}</p>
          ) : (
            <ul className="chips">
              {modules.map((name) => (
                <li key={name}>{name}</li>
              ))}
            </ul>
          )}
        </section>
        <section className="card" aria-labelledby="permissions-title">
          <h2 id="permissions-title">{t('home.permissionsTitle')}</h2>
          <p>{t('home.permissionsCount', { count: user.permissions.length })}</p>
        </section>
      </div>
    </div>
  );
}

/**
 * Prima luna deschisa a firmei curente („noiembrie 2026”), din perioadele contabile (C3 3.1). Informatie secundara:
 * fara drept, fara luna deschisa sau cu eroare, subtitlul ramane doar cu data.
 */
function useOpenPeriod(enabled: boolean): string | undefined {
  const years = useQuery({
    queryKey: ['finance', 'periods'],
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/finance/periods', { signal })),
    enabled,
    retry: false,
    meta: { optional: true },
  });
  const open = (years.data ?? [])
    .flatMap((y) => y.periods)
    .filter((p) => p.status === PERIOD_OPEN)
    .sort((a, b) => a.startDate.localeCompare(b.startDate))[0];
  return open === undefined ? undefined : `${monthName(open.startDate).toLocaleLowerCase('ro-RO')} ${open.startDate.slice(0, 4)}`;
}
