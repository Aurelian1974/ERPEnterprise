import { BookOpen, Settings } from 'lucide-react';
import { describe, expect, it } from 'vitest';
import { canSee, menuGroups, menuSections, moduleAccent, moduleForPath, visibleGroups, type MenuGroup } from './menu';

const groups: MenuGroup[] = [
  {
    module: 'Core',
    icon: Settings,
    items: [
      { id: 'partners', label: 'menu.home', path: '/parteneri', module: 'Core', permission: 'Core.Partner.View' },
      { id: 'users', label: 'menu.home', path: '/utilizatori', module: 'Core', permission: 'Core.User.Manage' },
    ],
  },
  {
    module: 'Finance',
    icon: BookOpen,
    items: [{ id: 'notes', label: 'menu.home', path: '/note', module: 'Finance', permission: 'Finance.Journal.View' }],
  },
];

describe('meniul', () => {
  it('arată doar ecranele permise ale modulelor active', () => {
    const visible = visibleGroups(groups, { modules: ['Core'], permissions: ['Core.Partner.View', 'Finance.Journal.View'] });

    expect(visible.map((group) => group.module)).toEqual(['Core']);
    expect(visible[0]?.items.map((item) => item.id)).toEqual(['partners']);
  });

  it('ascunde modulul fără niciun ecran permis', () => {
    expect(visibleGroups(groups, { modules: ['Core', 'Finance'], permissions: ['Core.Partner.View'] }).map((g) => g.module)).toEqual(['Core']);
  });

  it('un modul nelicențiat nu apare, chiar dacă rolul are permisiunea', () => {
    expect(visibleGroups(groups, { modules: ['Core'], permissions: ['Finance.Journal.View'] })).toEqual([]);
  });
});

describe('Finanțe și Contabilitate', () => {
  const labels = (permissions: string[]) => visibleGroups(menuGroups, { modules: ['Finance'], permissions }).map((g) => g.label);

  it('sunt meniuri separate: fiecare apare numai cu drepturile părții lui', () => {
    expect(labels(['Fin.Cash.View'])).toEqual(['menu.finance']);
    expect(labels(['Fin.JournalEntry.View'])).toEqual(['menu.accounting']);
    expect(labels(['Fin.Cash.View', 'Fin.Account.View'])).toEqual(['menu.finance', 'menu.accounting']);
  });
});

describe('Deconturi de cheltuieli', () => {
  it('apar în meniu cu oricare dintre drepturile deconturilor, deci și pentru aprobator', () => {
    const ids = (permission: string) => visibleGroups(menuGroups, { modules: ['Finance'], permissions: [permission] }).flatMap((g) => g.items.map((i) => i.id));
    for (const right of ['Create', 'Approve', 'Validate']) expect(ids(`Fin.ExpenseReport.${right}`)).toEqual(['expense-reports']);
    expect(ids('Fin.Advance.Manage')).not.toContain('expense-reports');
  });
});

describe('documentele de stoc', () => {
  it('apar în meniu cu editarea, cu validarea sau cu aprobarea lor, deci și pentru cine numai validează', () => {
    const paths = (right: string) =>
      visibleGroups(menuGroups, { modules: ['Inventory'], permissions: [`Inv.${right}`] }).flatMap((g) => g.items.map((i) => i.path.replace('/stocuri/', '')));
    const screens = {
      Transfer: ['note-predare', 'de-primit'],
      LoadUnload: ['incarcari-descarcari'],
      Consumption: ['bonuri-consum'],
      Custody: ['custodie'],
      ProductionNote: ['predare-produse'],
      LotChange: ['schimbari-lot'],
      RetailPrice: ['evaluare/modificari-pret'],
    };
    for (const [group, expected] of Object.entries(screens)) {
      expect(paths(`${group}.Edit`)).toEqual(expected);
      expect(paths(`${group}.Validate`)).toEqual(expected);
    }
    expect(paths('LoadUnload.Approve')).toEqual(screens.LoadUnload);
  });
});

describe('submeniurile', () => {
  it('grupează intrările pe submeniu, în ordinea primei apariții', () => {
    const items = [
      { id: 'a', label: 'menu.home', path: '/a', section: 'menu.bank' },
      { id: 'b', label: 'menu.home', path: '/b', section: 'menu.treasury' },
      { id: 'c', label: 'menu.home', path: '/c', section: 'menu.bank' },
    ] as const;
    expect(menuSections(items).map((s) => [s.section, s.items.map((i) => i.id)])).toEqual([
      ['menu.bank', ['a', 'c']],
      ['menu.treasury', ['b']],
    ]);
  });

  it('fiecare ecran din Finanțe și Contabilitate are submeniul lui', () => {
    const finance = menuGroups.filter((g) => g.module === 'Finance').flatMap((g) => g.items);
    expect(finance.filter((i) => i.section === undefined).map((i) => i.id)).toEqual([]);
  });
});

describe('accentul modulului (10 Interfață și temă vizuală)', () => {
  it('fiecare modul are accentul lui, iar unul necunoscut îl ia pe cel al Nucleului', () => {
    expect(moduleAccent('Core')).toBe('--accent-core');
    expect(moduleAccent('Finance')).toBe('--accent-finance');
    expect(moduleAccent('Wms')).toBe('--accent-stock');
    expect(moduleAccent('Necunoscut')).toBe('--accent-core');
  });

  it('banda din antet urmează ecranul deschis, cu potrivirea cea mai lungă', () => {
    expect(moduleForPath(groups, '/note')).toBe('Finance');
    expect(moduleForPath(groups, '/note/2026')).toBe('Finance');
    expect(moduleForPath(groups, '/parteneri')).toBe('Core');
    // Un ecran fără intrare în meniu (Acasă, 404) rămâne pe accentul Nucleului.
    expect(moduleForPath(groups, '/')).toBe('Core');
    // „/notebook” nu e sub „/note”: potrivirea e pe segmente, nu pe prefix de text.
    expect(moduleForPath(groups, '/notebook')).toBe('Core');
  });

  it('o intrare cu mai multe permisiuni apare cu oricare dintre ele (Configurare pentru auditor)', () => {
    const config = {
      id: 'config',
      label: 'menu.home',
      path: '/admin/config',
      module: 'Core',
      permission: ['Core.NumberSeries.Manage', 'Core.Audit.View'],
    } as const;
    expect(canSee(config, { modules: ['Core'], permissions: ['Core.Audit.View'] })).toBe(true);
    expect(canSee(config, { modules: ['Core'], permissions: ['Core.Partner.View'] })).toBe(false);
  });
});
