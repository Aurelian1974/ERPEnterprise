import { useState, type CSSProperties } from 'react';
import { PanelLeftClose, PanelLeftOpen } from 'lucide-react';
import { NavLink, useLocation } from 'react-router';
import type { CurrentUser } from '../api/session';
import { moduleName, t } from '../i18n';
import { helpItem, homeItem, menuGroups, menuSections, moduleAccent, visibleGroups, type MenuGroup, type MenuItem } from './menu';

/** Accentul modulului, pus pe grup: intrarea activa il arata ca banda (10, secțiunea 5). */
function accentStyle(module: string): CSSProperties {
  return { '--accent': `var(${moduleAccent(module)})` } as CSSProperties;
}

function groupKey(group: MenuGroup): string {
  return `${group.module}-${group.label ?? ''}`;
}

/** Ruta curenta e unul dintre ecrane (sau o subruta a lui). */
function containsPath(items: readonly MenuItem[], pathname: string): boolean {
  return items.some((item) => pathname === item.path || pathname.startsWith(`${item.path}/`));
}

function MenuLink({ item, nested = false }: { readonly item: MenuItem; readonly nested?: boolean }) {
  return (
    <NavLink to={item.path} className={nested ? 'item sub nested' : 'item sub'}>
      <span className="text">{t(item.label)}</span>
    </NavLink>
  );
}

/** Meniul lateral (macheta 02): Acasa, apoi modulele active cu ecranele permise. */
export function Sidebar({ user, groups = menuGroups }: { readonly user: CurrentUser; readonly groups?: readonly MenuGroup[] }) {
  const [collapsed, setCollapsed] = useState(false);
  // Alegerile explicite ale utilizatorului (grupuri si submeniuri); fara alegere, e deschis numai ce contine ecranul curent.
  const [expanded, setExpanded] = useState<Readonly<Record<string, boolean>>>({});
  const { pathname } = useLocation();
  const visible = visibleGroups(groups, user);

  return (
    <nav className={collapsed ? 'side collapsed' : 'side'} aria-label={t('menu.label')}>
      <NavLink to={homeItem.path} end className="item">
        {homeItem.icon !== undefined && <homeItem.icon className="ic" size={18} strokeWidth={1.75} aria-hidden="true" />}
        <span className="text">{t(homeItem.label)}</span>
      </NavLink>
      <NavLink to={helpItem.path} className="item" title={collapsed ? t(helpItem.label) : undefined}>
        {helpItem.icon !== undefined && <helpItem.icon className="ic" size={18} strokeWidth={1.75} aria-hidden="true" />}
        <span className="text">{t(helpItem.label)}</span>
      </NavLink>

      {visible.length > 0 && <div className="sec">{t('menu.modules')}</div>}
      {visible.map((group) => {
        const key = groupKey(group);
        const name = group.label === undefined ? moduleName(group.module) : t(group.label);
        const open = expanded[key] ?? containsPath(group.items, pathname);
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
              <group.icon className="ic" size={18} strokeWidth={1.75} aria-hidden="true" />
              <span className="text">{name}</span>
              <span className="chev text" aria-hidden="true" />
            </button>
            <div id={listId} hidden={!open}>
              {menuSections(group.items).map(({ section, items }) => {
                if (section === undefined) {
                  return items.map((item) => <MenuLink key={item.id} item={item} />);
                }
                const sectionKey = `${key}-${section}`;
                const sectionOpen = expanded[sectionKey] ?? containsPath(items, pathname);
                const sectionId = `menu-section-${sectionKey.replace(/[^A-Za-z0-9-]/g, '-')}`;
                return (
                  <div key={section} role="group" aria-label={t(section)}>
                    <button
                      type="button"
                      className={sectionOpen ? 'item section-head open' : 'item section-head'}
                      aria-expanded={sectionOpen}
                      aria-controls={sectionId}
                      onClick={() => setExpanded({ ...expanded, [sectionKey]: !sectionOpen })}
                    >
                      <span className="text">{t(section)}</span>
                      <span className="chev text" aria-hidden="true" />
                    </button>
                    <div id={sectionId} hidden={!sectionOpen}>
                      {items.map((item) => (
                        <MenuLink key={item.id} item={item} nested />
                      ))}
                    </div>
                  </div>
                );
              })}
            </div>
          </div>
        );
      })}

      <button type="button" className="side-foot" aria-expanded={!collapsed} onClick={() => setCollapsed(!collapsed)}>
        {collapsed ? (
          <PanelLeftOpen size={16} aria-hidden="true" />
        ) : (
          <>
            <PanelLeftClose size={16} aria-hidden="true" /> {t('menu.collapse')}
          </>
        )}
        {collapsed && <span className="sr-only">{t('menu.expand')}</span>}
      </button>
    </nav>
  );
}
