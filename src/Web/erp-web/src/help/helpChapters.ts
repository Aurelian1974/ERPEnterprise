import type { TextKey } from '../i18n';

/** O sectiune a ajutorului: titlul si paragrafele sau pasii ei (textele sunt chei de resurse). */
export interface HelpSection {
  readonly title: TextKey;
  readonly items: readonly TextKey[];
  /** Pasi numerotati in loc de paragrafe. */
  readonly steps?: boolean;
}

/** O eroare frecventa a ecranului: codul stabil al serverului si explicatia cu ce are de facut utilizatorul. */
export interface HelpError {
  readonly code: string;
  readonly text: TextKey;
}

/**
 * Un capitol al manualului (ajutorul pe trei niveluri: explicatia campului, panoul ecranului, manualul /ajutor). Acelasi capitol alimenteaza panoul lateral
 * al ecranului si pagina din manual, ca textele sa nu se dubleze.
 */
export interface HelpChapter {
  readonly id: string;
  /** Grupul din cuprinsul manualului (eticheta meniului). */
  readonly group: TextKey;
  /** Modulul din licenta; lipsa = disponibil oricui. */
  readonly module?: string;
  readonly title: TextKey;
  /** „Pe scurt”: ce face ecranul, intr-un paragraf. */
  readonly intro: TextKey;
  /** Ecranul descris, pentru „Deschide ecranul”. */
  readonly screen?: { readonly path: string; readonly label: TextKey };
  /** Pasii fluxului, afisati ca sir de etape in manual. */
  readonly flow?: readonly TextKey[];
  readonly sections: readonly HelpSection[];
  readonly errors?: readonly HelpError[];
  /** Capitolele inrudite („Vezi și”). */
  readonly seeAlso?: readonly string[];
}

export const helpChapters: readonly HelpChapter[] = [
  {
    id: 'comenzi-furnizor',
    group: 'module.Purchasing',
    module: 'Purchasing',
    title: 'help.po.title',
    intro: 'help.po.intro',
    screen: { path: '/achizitii/comenzi', label: 'menu.purchaseOrders' },
    flow: ['help.po.flow.1', 'help.po.flow.2', 'help.po.flow.3', 'help.po.flow.4', 'help.po.flow.5', 'help.po.flow.6'],
    sections: [
      {
        title: 'help.po.steps.title',
        steps: true,
        items: ['help.po.steps.1', 'help.po.steps.2', 'help.po.steps.3', 'help.po.steps.4', 'help.po.steps.5', 'help.po.steps.6'],
      },
      { title: 'help.po.header.title', items: ['help.po.header.1', 'help.po.header.2', 'help.po.header.3', 'help.po.header.4'] },
      { title: 'help.po.price.title', items: ['help.po.price.1', 'help.po.price.2', 'help.po.price.3'] },
      { title: 'help.po.status.title', items: ['help.po.status.1', 'help.po.status.2', 'help.po.status.3', 'help.po.status.4'] },
      { title: 'help.po.after.title', items: ['help.po.after.1', 'help.po.after.2', 'help.po.after.3'] },
    ],
    errors: [
      { code: '53201', text: 'help.po.err.53201' },
      { code: '53202', text: 'help.po.err.53202' },
      { code: '53204', text: 'help.po.err.53204' },
      { code: '53207', text: 'help.po.err.53207' },
      { code: '53210', text: 'help.po.err.53210' },
      { code: '53212', text: 'help.po.err.53212' },
    ],
    seeAlso: ['familii-articole'],
  },
  {
    id: 'familii-articole',
    group: 'menu.nomenclatures',
    title: 'help.family.title',
    intro: 'help.family.intro',
    screen: { path: '/nomenclatoare/familii-articole', label: 'menu.itemFamilies' },
    sections: [
      { title: 'help.family.before.title', items: ['help.family.before.1', 'help.family.before.2'] },
      {
        title: 'help.family.steps.title',
        steps: true,
        items: [
          'help.family.steps.1',
          'help.family.steps.2',
          'help.family.steps.3',
          'help.family.steps.4',
          'help.family.steps.5',
          'help.family.steps.6',
          'help.family.steps.7',
        ],
      },
      { title: 'help.family.templates.title', items: ['help.family.templates.1', 'help.family.templates.2', 'help.family.templates.3'] },
      { title: 'help.family.stock.title', items: ['help.family.stock.1', 'help.family.stock.2'] },
      { title: 'help.family.cn.title', items: ['help.family.cn.1', 'help.family.cn.2', 'help.family.cn.3'] },
      { title: 'help.family.lock.title', items: ['help.family.lock.1', 'help.family.lock.2', 'help.family.lock.3'] },
    ],
    seeAlso: ['liste-valori'],
  },
  {
    id: 'liste-valori',
    group: 'menu.config',
    title: 'help.vl.title',
    intro: 'help.vl.intro',
    screen: { path: '/admin/config/liste-valori', label: 'config.tab.valueLists' },
    sections: [
      { title: 'help.vl.use.title', items: ['help.vl.use.1', 'help.vl.use.2'] },
      { title: 'help.vl.steps.title', steps: true, items: ['help.vl.steps.1', 'help.vl.steps.2', 'help.vl.steps.3', 'help.vl.steps.4'] },
      { title: 'help.vl.fields.title', items: ['help.vl.fields.1', 'help.vl.fields.2', 'help.vl.fields.3', 'help.vl.fields.4', 'help.vl.fields.5'] },
      { title: 'help.vl.groups.title', items: ['help.vl.groups.1', 'help.vl.groups.2'] },
      { title: 'help.vl.palette.title', items: ['help.vl.palette.1', 'help.vl.palette.2'] },
      { title: 'help.vl.inactive.title', items: ['help.vl.inactive.1'] },
    ],
    seeAlso: ['familii-articole'],
  },
];

export function helpChapter(id: string): HelpChapter | undefined {
  return helpChapters.find((c) => c.id === id);
}
