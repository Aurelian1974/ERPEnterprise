import { useState } from 'react';
import { ChevronDown, ChevronRight, PanelLeftClose, PanelLeftOpen } from 'lucide-react';
import { Navigate, NavLink, useLocation, useOutletContext } from 'react-router';
import type { CurrentUser } from '../api/session';
import { t } from '../i18n';
import { CONFIG_FAMILIES, CONFIG_TABS, fold, type ConfigFamily, type ConfigTab } from './configTabs';

const NAV_HIDDEN_KEY = 'erp.config.navHidden';

function readNavHidden(): boolean {
  try {
    return localStorage.getItem(NAV_HIDDEN_KEY) === '1';
  } catch {
    return false;
  }
}

function writeNavHidden(hidden: boolean) {
  try {
    if (hidden) {
      localStorage.setItem(NAV_HIDDEN_KEY, '1');
    } else {
      localStorage.removeItem(NAV_HIDDEN_KEY);
    }
  } catch {
    // Preferinta e doar o comoditate: fara stocare, meniul ramane vizibil.
  }
}

/**
 * Administrare › Configurare (02.01, 11.1): meniu lateral propriu cu cautare si familii pliabile, tab-ul ales in dreapta.
 * Tab-urile vin din registrul {@link CONFIG_TABS} si apar dupa permisiuni si modulele licentiate.
 */
export function ConfigPage() {
  const user = useOutletContext<CurrentUser>();
  const path = useLocation().pathname;
  const allowed = CONFIG_TABS.filter((tab) => tab.allowed(user));
  const slug = path.replace(/\/+$/, '').split('/').pop() ?? '';
  const current = allowed.find((tab) => tab.slug === slug);
  // Fara tab cerut (sau fara dreptul lui), primul tab permis: un auditor ajunge direct in Audit.
  const first = allowed[0];
  if (current === undefined && first !== undefined) {
    return <Navigate to={`/admin/config/${first.slug}`} replace />;
  }
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.admin')} › {t('menu.config')}
        {current !== undefined && ` › ${t(current.label)}`}
      </div>
      <div className="head">
        <div>
          <h1>{t('config.title')}</h1>
          <div className="sub2">{t('config.subtitle')}</div>
        </div>
      </div>
      {current !== undefined && <ConfigLayout tabs={allowed} current={current} user={user} />}
    </div>
  );
}

function ConfigLayout({ tabs, current, user }: { readonly tabs: readonly ConfigTab[]; readonly current: ConfigTab; readonly user: CurrentUser }) {
  const [hidden, setHidden] = useState(readNavHidden);
  const toggle = () => {
    writeNavHidden(!hidden);
    setHidden(!hidden);
  };
  return (
    <div className={hidden ? 'config-layout nav-hidden' : 'config-layout'}>
      {hidden ? (
        <button type="button" className="config-nav-show" onClick={toggle} title={t('config.nav.show')} aria-label={t('config.nav.show')}>
          <PanelLeftOpen size={16} aria-hidden="true" />
          <current.icon size={16} aria-hidden="true" />
          {t(current.label)}
        </button>
      ) : (
        <ConfigNav tabs={tabs} current={current} onHide={toggle} />
      )}
      <div className="config-body">{current.render(user)}</div>
    </div>
  );
}

/** Meniul ecranului: cautare (fara diacritice), familii pliabile; familia tab-ului curent e deschisa. */
export function ConfigNav({ tabs, current, onHide }: { readonly tabs: readonly ConfigTab[]; readonly current: ConfigTab; readonly onHide?: () => void }) {
  const [query, setQuery] = useState('');
  // Alegerile explicite ale utilizatorului; fara alegere, e deschisa numai familia tab-ului curent.
  const [open, setOpen] = useState<Readonly<Partial<Record<ConfigFamily, boolean>>>>({});
  const needle = fold(query.trim());
  const matches = (tab: ConfigTab) => needle === '' || fold(t(tab.label)).includes(needle) || fold(t(`config.family.${tab.family}`)).includes(needle);
  const families = CONFIG_FAMILIES.map((family) => ({ family, items: tabs.filter((tab) => tab.family === family && matches(tab)) })).filter(
    (f) => f.items.length > 0,
  );

  return (
    <nav className="config-nav" aria-label={t('menu.config')}>
      <div className="config-nav-top">
        <input
          type="search"
          className="config-search"
          placeholder={t('config.nav.search')}
          aria-label={t('config.nav.search')}
          value={query}
          onChange={(e) => setQuery(e.target.value)}
        />
        {onHide !== undefined && (
          <button type="button" className="btn ghost" onClick={onHide} title={t('config.nav.hide')} aria-label={t('config.nav.hide')}>
            <PanelLeftClose size={16} aria-hidden="true" />
          </button>
        )}
      </div>
      {families.length === 0 && <p className="muted config-nav-empty">{t('config.nav.noMatch')}</p>}
      {families.map(({ family, items }) => {
        const expanded = needle !== '' || (open[family] ?? family === current.family);
        const id = `config-family-${family}`;
        return (
          <div key={family} className="config-family">
            <button
              type="button"
              className="config-family-head"
              aria-expanded={expanded}
              aria-controls={id}
              onClick={() => setOpen({ ...open, [family]: !expanded })}
            >
              {expanded ? <ChevronDown className="chev" size={14} aria-hidden="true" /> : <ChevronRight className="chev" size={14} aria-hidden="true" />}
              <span className="family-name">{t(`config.family.${family}`)}</span>
              <span className="count">{items.length}</span>
            </button>
            {expanded && (
              <div id={id} className="config-family-items">
                {items.map((tab) => (
                  <NavLink key={tab.slug} to={`/admin/config/${tab.slug}`} className="config-link">
                    <tab.icon className="ic" size={16} strokeWidth={1.75} aria-hidden="true" />
                    {t(tab.label)}
                    {tab.Badge !== undefined && <tab.Badge />}
                  </NavLink>
                ))}
              </div>
            )}
          </div>
        );
      })}
    </nav>
  );
}
