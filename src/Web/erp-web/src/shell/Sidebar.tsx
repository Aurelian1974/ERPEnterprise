import { useState, type CSSProperties } from 'react';
import { NavLink, useLocation } from 'react-router';
import type { CurrentUser } from '../api/session';
import { moduleName, t } from '../i18n';
import { homeItem, menuGroups, moduleAccent, visibleGroups, type MenuGroup } from './menu';

/** Accentul modulului, pus pe grup: intrarea activa il arata ca banda (10, secțiunea 5). */
function accentStyle(module: string): CSSProperties {
  return { '--accent': `var(${moduleAccent(module)})` } as CSSProperties;
}

function groupKey(group: MenuGroup): string {
  return `${group.module}-${group.label ?? ''}`;
}

/** Ruta curenta e un ecran al grupului (sau o subruta a lui). */
function containsPath(group: MenuGroup, pathname: string): boolean {
  return group.items.some((item) => pathname === item.path || pathname.startsWith(`${item.path}/`));
}

/** Meniul lateral (macheta 02): Acasa, apoi modulele active cu ecranele permise. */
export function Sidebar({ user, groups = menuGroups }: { readonly user: CurrentUser; readonly groups?: readonly MenuGroup[] }) {
  const [collapsed, setCollapsed] = useState(false);
  // Alegerile explicite ale utilizatorului; fara alegere, e deschis numai grupul ecranului curent.
  const [expanded, setExpanded] = useState<Readonly<Record<string, boolean>>>({});
  const { pathname } = useLocation();
  const visible = visibleGroups(groups, user);

  return (
    <nav className={collapsed ? 'side collapsed' : 'side'} aria-label={t('menu.label')}>
      <NavLink to={homeItem.path} end className="item">
        <span className="ic" aria-hidden="true">{homeItem.icon}</span>
        <span className="text">{t(homeItem.label)}</span>
      </NavLink>

      {visible.length > 0 && <div className="sec">{t('menu.modules')}</div>}
      {visible.map((group) => {
        const key = groupKey(group);
        const name = group.label === undefined ? moduleName(group.module) : t(group.label);
        const open = expanded[key] ?? containsPath(group, pathname);
        const listId = `menu-group-${key}`;
        return (
          <div key={key} className="group" role="group" style={accentStyle(group.module)} aria-label={name}>
            <button
              type="button"
              className={open ? 'item group-head open' : 'item group-head'}
              aria-expanded={open}
              aria-controls={listId}
              title={collapsed ? name : undefined}
              onClick={() => setExpanded({ ...expanded, [key]: !open })}
            >
              <span className="ic" aria-hidden="true">{group.icon}</span>
              <span className="text">{name}</span>
              <span className="chev text" aria-hidden="true">{open ? '▾' : '▸'}</span>
            </button>
            <div id={listId} hidden={!open}>
              {group.items.map((item) => (
                <NavLink key={item.id} to={item.path} className="item sub">
                  <span className="text">{t(item.label)}</span>
                </NavLink>
              ))}
            </div>
          </div>
        );
      })}

      <button type="button" className="side-foot" aria-expanded={!collapsed} onClick={() => setCollapsed(!collapsed)}>
        {collapsed ? '»' : `« ${t('menu.collapse')}`}
        {collapsed && <span className="sr-only">{t('menu.expand')}</span>}
      </button>
    </nav>
  );
}
