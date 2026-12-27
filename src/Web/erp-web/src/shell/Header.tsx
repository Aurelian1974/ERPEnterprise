import { useCallback, useMemo, useRef, useState, type CSSProperties } from 'react';
import { useLocation } from 'react-router';
import { DropDownListComponent } from '@syncfusion/ej2-react-dropdowns';
import { useQueryClient } from '@tanstack/react-query';
import { companyStore } from '../app/company';
import { contextOptions, nodeStore, useContextNode } from '../app/node';
import { isWriting, watchWrites } from '../api/pendingWrites';
import { useNotifier } from '../components/Notifier';
import { screenLock } from '../components/screenLock';
import { ConfirmLeaveDialog, unsavedChanges } from '../components/UnsavedChanges';
import { DropDownButtonComponent, type MenuEventArgs } from '@syncfusion/ej2-react-splitbuttons';
import type { CurrentUser } from '../api/session';
import { t } from '../i18n';
import { browser } from '../app/browser';
import { nodeId } from '../org/orgTree';
import { menuGroups, moduleAccent, moduleForPath } from './menu';
import { signOut } from './signOut';
import { NotificationBell } from '../notifications/NotificationBell';

const companiesPath = '/admin/firme';
const companyFields = { text: 'text', value: 'value' };
const companyAttributes = { 'aria-label': t('header.company') };

const userActions = [
  { id: 'password', text: t('user.changePassword') },
  { id: '2fa', text: t('user.twoFactor') },
  { separator: true },
  { id: 'signout', text: t('user.signOut') },
];

export function initials(name: string): string {
  const parts = name
    .trim()
    .split(/\s+/)
    .filter((part) => part.length > 0);
  const first = parts[0]?.charAt(0) ?? '';
  const last = parts.length > 1 ? (parts[parts.length - 1]?.charAt(0) ?? '') : '';
  return `${first}${last}`.toLocaleUpperCase('ro-RO') || '?';
}

function onUserAction(args: MenuEventArgs): void {
  switch (args.item.id) {
    case 'password':
      browser.navigate('/account/password');
      break;
    case '2fa':
      browser.navigate('/cont/2fa');
      break;
    case 'signout':
      void signOut();
      break;
  }
}

/**
 * Ruleaza actiunea dupa ce Syncfusion a scos lista din pagina: evenimentul „close” vine la inceputul animatiei de
 * inchidere, iar o re-randare in timpul animatiei lasa lista blocata deschisa. Limita de timp acopera o lista neeliminata.
 */
function afterPopupRemoved(popupId: string, action: () => void): void {
  if (!document.getElementById(popupId)) {
    action();
    return;
  }
  const finish = () => {
    observer.disconnect();
    window.clearTimeout(timer);
    action();
  };
  const observer = new MutationObserver(() => {
    if (!document.getElementById(popupId)) {
      finish();
    }
  });
  observer.observe(document.body, { childList: true });
  const timer = window.setTimeout(finish, 1500);
}

interface CompanySwitch {
  readonly id: number;
  readonly name: string;
  /** Asteapta salvarile pornite pana acum si cat e deschis dialogul; `false` daca vreuna a esuat. */
  readonly saved: () => Promise<boolean>;
}

/** Antetul (macheta 02): firma curenta, notificarile, utilizatorul. */
export function Header({ user }: { readonly user: CurrentUser }) {
  const queryClient = useQueryClient();
  // Banda de sub antet poarta accentul modulului ecranului deschis (10, secțiunea 5).
  const { pathname } = useLocation();
  const accent = useMemo(() => ({ '--accent': `var(${moduleAccent(moduleForPath(menuGroups, pathname))})` }) as CSSProperties, [pathname]);
  // Lista stabila (TanStack Query pastreaza referinta cand datele nu se schimba): fara relegarea selectorului la randare (UI-12).
  const companyOptions = useMemo(() => user.companies.map((c) => ({ value: c.id, text: c.name })), [user.companies]);
  // Proprietati stabile: Syncfusion reaplica la randare proprietatile cu alta referinta si poate inchide lista deschisa.
  // Alegerea utilizatorului se marcheaza la „select” (singurul eveniment sigur al interactiunii; „change” vine si la relegare)
  // si se aplica dupa inchiderea listei: o re-randare in timpul selectiei/inchiderii lasa lista deschisa, iar urmatoarea
  // alegere ramane fara efect. Fara lista deschisa (alegere cu tastatura) se aplica direct la „change”.
  const pendingCompany = useRef<number | null>(null);
  const popupOpen = useRef(false);
  // La „Raman” in confirmare, selectorul se recreeaza ca sa arate iar firma curenta.
  const [revision, setRevision] = useState(0);
  // Firma aleasa, cat se cere confirmarea sau se asteapta o salvare pornita; atunci dialogul e deschis.
  const [companySwitch, setCompanySwitch] = useState<CompanySwitch | null>(null);
  const [switching, setSwitching] = useState(false);
  const { notify } = useNotifier();
  const keepCompany = useCallback(() => {
    setCompanySwitch(null);
    setSwitching(false);
    setRevision((r) => r + 1);
  }, []);
  // Exceptia aprobata de la UI-12 (Aurelian, 25.12.2026): la schimbarea firmei aplicatia se reincarca intreaga, ca datele firmei vechi sa nu
  // ramana in memorie.
  const switchCompany = useCallback(
    async (next: CompanySwitch) => {
      setSwitching(true);
      if (!(await next.saved())) {
        // O salvare a esuat: eroarea ei trebuie vazuta, deci ecranul ramane.
        notify(t('header.switchCompany.stopped'), 'error');
        keepCompany();
        return;
      }
      unsavedChanges.clear();
      companyStore.rememberForReload(next.id);
      // Pana se descarca pagina, un clic ar porni o scriere al carei raspuns nu s-ar mai vedea; blocarea o ridica reincarcarea.
      screenLock.acquire();
      if (pathname === companiesPath) {
        // Ecranul Firme arata firma aleasa, nu nodul ramas in adresa.
        browser.replace(`${companiesPath}?nod=${nodeId('company', next.id)}`);
      } else {
        browser.reload();
      }
    },
    [keepCompany, notify, pathname],
  );
  // Se intreaba numai cand se pierde ceva: toate ecranele isi anunta modificarile nesalvate (UI-18, R236). O salvare pornita se asteapta
  // cu dialogul deschis, dar fara intrebare; cat raspunsul ei nu a venit, ce salveaza ea conteaza inca nesalvat.
  const applyPendingCompany = useCallback(() => {
    const company = user.companies.find((c) => c.id === pendingCompany.current);
    pendingCompany.current = null;
    if (company === undefined || company.id === user.companyId) {
      return;
    }
    const next = { id: company.id, name: company.name, saved: watchWrites() };
    const asks = unsavedChanges.any();
    if (asks || isWriting()) {
      setCompanySwitch(next);
    }
    if (!asks) {
      void switchCompany(next);
    }
  }, [switchCompany, user.companies, user.companyId]);
  // Nodul din antet (21.11.2026): decide proprietarul articolelor si partenerilor noi si filtreaza listele lor.
  const nodeOptions = useMemo(() => contextOptions(user), [user]);
  const currentNode = useContextNode(user);
  const onNodeChange = useCallback(
    async (key: string) => {
      if (!(await unsavedChanges.confirmDiscard())) {
        setRevision((r) => r + 1);
        return;
      }
      nodeStore.set(user.companyId, key);
      void queryClient.invalidateQueries({ queryKey: ['core', 'items'] });
      void queryClient.invalidateQueries({ queryKey: ['core', 'partners'] });
    },
    [queryClient, user.companyId],
  );
  const onCompanySelect = useCallback((args: { itemData: { value?: unknown } | null }) => {
    const companyId = Number(args.itemData?.value);
    pendingCompany.current = Number.isInteger(companyId) && companyId > 0 ? companyId : null;
  }, []);
  const onCompanyChange = useCallback(() => {
    if (!popupOpen.current) {
      applyPendingCompany();
    }
  }, [applyPendingCompany]);
  const onCompanyOpen = useCallback(() => {
    popupOpen.current = true;
  }, []);
  const onCompanyClose = useCallback(() => {
    popupOpen.current = false;
    afterPopupRemoved('company_popup', applyPendingCompany);
  }, [applyPendingCompany]);
  return (
    <header className="top" style={accent}>
      <a className="brand" href="/">
        <span className="mark" aria-hidden="true">
          E
        </span>
        {t('app.name')}
      </a>
      <div className="top-right">
        <div className="company">
          <span className="company-label" aria-hidden="true">
            {t('header.company')}
          </span>
          <DropDownListComponent
            // Syncfusion nu mai proceseaza alegerea dupa relegarea listei; o lista noua (firma adaugata) recreeaza selectorul.
            key={`${companyOptions.map((c) => c.value).join(',')}#${revision}`}
            id="company"
            htmlAttributes={companyAttributes}
            dataSource={companyOptions}
            fields={companyFields}
            value={user.companyId > 0 ? user.companyId : null}
            placeholder={t('header.noCompany')}
            enabled={user.companies.length > 1 || (user.companies.length === 1 && user.companyId !== user.companies[0]?.id)}
            select={onCompanySelect}
            change={onCompanyChange}
            open={onCompanyOpen}
            close={onCompanyClose}
            width="240px"
          />
          {user.companyId > 0 && nodeOptions.length > 0 && (
            <select
              key={`node#${revision}`}
              className="node-select"
              aria-label={t('header.node')}
              title={t('header.node')}
              value={currentNode}
              disabled={nodeOptions.length < 2}
              onChange={(e) => void onNodeChange(e.target.value)}
            >
              {nodeOptions.map((o) => (
                <option key={o.value} value={o.value}>
                  {o.text}
                </option>
              ))}
            </select>
          )}
        </div>
        <NotificationBell enabled />
        <DropDownButtonComponent
          cssClass="user e-flat"
          items={userActions}
          select={onUserAction}
          // Componenta nu transmite aria-label; eticheta accesibila se pune pe butonul creat.
          ref={(button: DropDownButtonComponent | null) => button?.element.setAttribute('aria-label', t('header.userMenu'))}
        >
          <span className="avatar" aria-hidden="true">
            {initials(user.displayName)}
          </span>
          <span className="user-name">{user.displayName}</span>
        </DropDownButtonComponent>
      </div>
      <ConfirmLeaveDialog
        open={companySwitch !== null}
        title={t('header.switchCompany.title')}
        text={switching ? t('header.switchCompany.waiting') : t('header.switchCompany.text', { company: companySwitch?.name ?? '' })}
        leave={t('header.switchCompany.confirm')}
        busy={switching}
        onStay={keepCompany}
        onLeave={() => {
          if (companySwitch !== null) {
            void switchCompany(companySwitch);
          }
        }}
      />
    </header>
  );
}
