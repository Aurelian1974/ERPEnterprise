import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { CurrentUser } from '../api/session';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import {
  answerLeave,
  changeReads,
  expectClean,
  expectDirty,
  expectLockedUntil,
  expectSaveCycle,
  failWrites,
  held,
  noQuestion,
  notifierMock,
  rereadAll,
  showScreen,
  writes,
} from '../testing/formHarness';
import { AddressTypesTab } from './AddressTypesTab';
import { DuplicatesTab } from './DuplicatesTab';
import { ImportTab } from './ImportTab';
import { LicenseTab } from './LicenseTab';
import { OutboxTab } from './OutboxTab';
import { PartnerGroupsTab } from './PartnerGroupsTab';
import { PropertiesTab } from './PropertiesTab';
import { PublicHolidaysTab } from './PublicHolidaysTab';
import { SeriesTab } from './SeriesTab';
import { SettingsTab } from './SettingsTab';

// Ecranele din Administrare › Configurare: fiecare formular e păzit, alegerea altui rând întreabă numai de el, iar ce rămâne pe ecran după
// salvare pleacă de la versiunea nouă (UI-18, R236-7).

const downloads = vi.hoisted(() => ({ run: (): Promise<void> => Promise.resolve() }));

vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../api/download', async (original) => ({ ...(await original<object>()), downloadFile: () => downloads.run() }));
vi.mock('../components/Notifier', async () => (await import('../testing/formHarness')).notifierMock);
vi.mock('../components/DateInput', async () => (await import('../testing/formHarness')).dateInputMock);
vi.mock('../components/Field', async (original) => {
  const { fieldMock } = await import('../testing/formHarness');
  const { SelectField } = fieldMock;
  const NumberField = (props: Parameters<typeof SelectField>[0]) => <SelectField {...props} numeric />;
  return { ...(await original<object>()), ...fieldMock, NumberField, SwitchField: () => null };
});
vi.mock('../api/session', async (original) => ({ ...(await original<object>()), useCurrentUser: () => ({ data: { modules: [] } }) }));
vi.mock('@syncfusion/ej2-react-grids', () => ({
  GridComponent: ({ dataSource, rowSelected }: { dataSource: readonly { id: number }[]; rowSelected: (args: { data: unknown }) => void }) => (
    <ul>
      {dataSource.map((row) => (
        <li key={row.id}>
          <button onClick={() => rowSelected({ data: row })}>{`rândul ${String(row.id)}`}</button>
        </li>
      ))}
    </ul>
  ),
  ColumnsDirective: () => null,
  ColumnDirective: () => null,
  Inject: () => null,
  Sort: {},
}));

afterEach(() => {
  unsavedChanges.clear();
  vi.restoreAllMocks();
  downloads.run = () => Promise.resolve();
});

const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const field = (key: TextKey, index = 0) => {
  const target = screen.getAllByLabelText(t(key))[index];
  if (target === undefined) throw new Error(t(key));
  return target;
};
const press = (name: string, index = 0) => {
  const target = screen.getAllByRole('button', { name })[index];
  if (target === undefined) throw new Error(name);
  fireEvent.click(target);
};
const save = (index = 0) => press(t('common.save'), index);
const shown = (value: string) => screen.queryAllByDisplayValue(value).length > 0;
const calls = () => writes.map((w) => w.call);
const lastBody = () => writes.at(-1)?.body as Record<string, unknown>;
const fails = () => {
  throw new Error('Serverul nu răspunde.');
};
const settle = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
/** Răspunsul unei scrieri vine după ce ecranul a primit datele citite înaintea ei, ca prin rețea. */
const later = (answer: unknown) => () => new Promise((resolve) => setTimeout(() => resolve(answer), 5));

const user = {
  companyId: 1,
  userId: 1,
  modules: [],
  companies: [],
  permissions: ['Core.Partner.Manage', 'Core.Item.Manage'],
} as unknown as CurrentUser;
const row = (id: number, name: string, patch: object = {}) => ({ id, code: `C${String(id)}`, name, sortOrder: 10, isActive: true, rowVersion: 'V1', ...patch });

/** Un formular început: „Rămân” păstrează ce s-a scris, „Renunț” deschide ce s-a cerut. */
const expectAsks = async (go: () => void, written: string, opened: () => boolean) => {
  await expectDirty();
  go();
  await answerLeave(false);
  expect(shown(written)).toBe(true);
  go();
  await answerLeave(true);
  await waitFor(() => expect(opened()).toBe(true));
  expect(shown(written)).toBe(false);
};

describe('nomenclatoarele cu fișă în dreapta', () => {
  it.each([
    [
      'tipurile de adrese',
      <AddressTypesTab key="a" />,
      '/api/core/org/lookups',
      { addressTypes: [row(1, 'Sediu'), row(2, 'Depozit')], documentTypes: [] },
      'addressType.name',
      'addressType.new',
      'PUT /api/core/address-types/{id}',
    ],
    [
      'grupele de parteneri',
      <PartnerGroupsTab key="p" />,
      '/api/core/partners/lookups',
      { groups: [row(1, 'Sediu'), row(2, 'Depozit')] },
      'field.name',
      'partnerGroup.new',
      'PUT /api/core/partner-groups/{id}',
    ],
  ] as const)('%s: alt rând și „nou” întreabă, salvarea încheie, recitirea eșuată nu ascunde nimic', async (_, element, path, data, name, add, call) => {
    const { client } = showScreen(element, { reads: { [path]: data } });
    fireEvent.click(await screen.findByRole('button', { name: 'rândul 1' }));
    await expectClean();
    type(field(name), 'Scris');
    await expectAsks(
      () => press('rândul 2'),
      'Scris',
      () => shown('Depozit'),
    );
    type(field(name), 'Scris');
    await expectAsks(
      () => press(t(add)),
      'Scris',
      () => !shown('Depozit'),
    );
    press('rândul 1');
    await screen.findByDisplayValue('Sediu');
    type(field(name), 'Scris');
    press('rândul 1');
    noQuestion();
    changeReads({ [path]: fails });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    expect(screen.getByRole('button', { name: 'rândul 2' })).toBeInTheDocument();
    await expectSaveCycle(() => save());
    expect(calls().at(-1)).toBe(call);
    expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'V1' });
    await waitFor(() => expect(shown('Scris')).toBe(false));
  });
});

const series = (id: number, prefix: string) => ({
  id,
  documentTypeCode: 'INV',
  documentTypeName: 'Factură',
  branchId: null,
  branchName: null,
  prefix,
  year: new Date().getFullYear(),
  nextNumber: 1,
  padding: 6,
  isFiscal: false,
  isDefault: true,
  autoRollover: false,
  usedCount: 0,
  lastUsedAt: null,
  closedAt: null,
  rowVersion: 'V1',
});
const rule = (id: number, prefix: string) => ({
  id,
  documentTypeCode: 'INV',
  documentTypeName: `Factură ${prefix}`,
  priority: 10,
  userId: null,
  branchId: null,
  locationId: null,
  partnerScope: null,
  prefix,
  isActive: true,
  rowVersion: 'V1',
});
const seriesReads = {
  '/api/core/companies/{companyId}/number-series': [series(1, 'AAA'), series(2, 'BBB')],
  '/api/core/companies/{companyId}/number-series-rules': { rules: [rule(1, 'aaa'), rule(2, 'bbb')], users: [] },
  '/api/core/org/lookups': { addressTypes: [], documentTypes: [{ code: 'INV', name: 'Factură' }] },
  '/api/core/org/tree': { branches: [], locations: [] },
};
const ruleForm = () => within(screen.getByRole('form', { name: t('seriesRule.edit') }));

describe('seriile de documente și regulile lor', () => {
  const open = async () => {
    const view = showScreen(<SeriesTab user={user} />, { reads: seriesReads });
    await screen.findByText('Factură aaa');
    fireEvent.click(await screen.findByRole('button', { name: 'rândul 1' }));
    fireEvent.click(screen.getByText('Factură aaa'));
    await expectClean();
    return view;
  };

  it('alegerea altei serii întreabă numai de serie, iar a altei reguli numai de regulă', async () => {
    await open();
    type(ruleForm().getByRole('spinbutton'), '77');
    await expectDirty();
    press('rândul 2');
    noQuestion();
    await screen.findByDisplayValue('BBB');
    expect(shown('77')).toBe(true);

    type(field('series.prefix'), 'SCRIS');
    await expectAsks(
      () => press('rândul 1'),
      'SCRIS',
      () => shown('AAA'),
    );
    expect(shown('77')).toBe(true);
    type(field('series.prefix'), 'SCRIS');
    await expectAsks(
      () => fireEvent.click(screen.getByText('Factură bbb')),
      '77',
      () => shown('10'),
    );
    expect(shown('SCRIS')).toBe(true);
    type(field('series.prefix'), 'AAA');
    type(ruleForm().getByRole('spinbutton'), '78');
    await expectAsks(
      () => press(t('seriesRule.add')),
      '78',
      () => shown('10'),
    );
  });

  it('salvarea seriei și a regulii; un clic pe rândul deschis nu întreabă', async () => {
    await open();
    type(field('series.prefix'), 'SCRIS');
    press('rândul 1');
    noQuestion();
    await expectSaveCycle(() => save());
    expect(calls().at(-1)).toBe('PUT /api/core/companies/{companyId}/number-series/{id}');
    await waitFor(() => expect(shown('SCRIS')).toBe(false));

    type(ruleForm().getByRole('spinbutton'), '77');
    await expectSaveCycle(() => save());
    expect(calls().at(-1)).toBe('PUT /api/core/companies/{companyId}/number-series-rules/{id}');
    expect(lastBody()).toMatchObject({ priority: 77, rowVersion: 'V1' });
    await waitFor(() => expect(screen.queryByRole('form', { name: t('seriesRule.edit') })).toBeNull());
  });

  it('închiderea seriei cu modificări nesalvate întreabă întâi; „Rămân” nu trimite nimic', async () => {
    await open();
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false);
    type(field('series.prefix'), 'SCRIS');
    await expectDirty();
    press(t('series.close'));
    await answerLeave(false);
    await settle();
    expect(confirm).not.toHaveBeenCalled();
    press(t('series.close'));
    await answerLeave(true);
    await waitFor(() => expect(confirm).toHaveBeenCalledOnce());
    // Închiderea nu s-a mai făcut: ce era scris rămâne și e păzit din nou.
    await expectDirty();
    expect(calls()).toEqual([]);
    confirm.mockReturnValue(true);
    press(t('series.close'));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual(['POST /api/core/companies/{companyId}/number-series/{id}/close']));
    await expectClean();
  });

  it('recitirea eșuată a listelor nu ia de pe ecran seria începută', async () => {
    const { client } = await open();
    type(field('series.prefix'), 'SCRIS');
    changeReads(Object.fromEntries(Object.keys(seriesReads).map((path) => [path, fails])));
    await rereadAll(client);
    expect(shown('SCRIS')).toBe(true);
    expect(screen.getByRole('button', { name: 'rândul 2' })).toBeInTheDocument();
  });

  it('altă firmă din adresă: după „Renunț” seria și regula firmei dinainte se închid', async () => {
    const { router } = await open();
    type(field('series.prefix'), 'SCRIS');
    await expectDirty();
    await act(() => router.navigate('/?firma=2'));
    await answerLeave(false);
    expect(shown('SCRIS')).toBe(true);
    await act(() => router.navigate('/?firma=2'));
    await answerLeave(true);
    await screen.findByText(t('org.selectNode'));
    await screen.findByText('Factură aaa');
    expect(screen.queryByRole('form', { name: t('seriesRule.edit') })).toBeNull();
  });
});

const definition = (id: number, name: string, patch: object = {}) => ({
  id,
  entityType: 'Partner',
  code: `P${String(id)}`,
  name,
  dataType: 1,
  appliesTo: 3,
  section: 'General',
  sortOrder: 100,
  isRequired: false,
  isFilterable: false,
  companyId: null,
  isActive: true,
  usageCount: 0,
  rowVersion: 'V1',
  options: [],
  ...patch,
});
const definitionsPath = '/api/core/property-definitions';

describe('proprietățile', () => {
  const open = async (rows: readonly object[] = [definition(1, 'Talie'), definition(2, 'Zonă')]) => {
    const view = showScreen(<PropertiesTab />, {
      reads: { [definitionsPath]: rows, '/api/core/partners/lookups': { companies: [] } },
      writes: { [`${definitionsPath}/{id}`]: later({ id: 1, rowVersion: 'NOU' }) },
    });
    fireEvent.click(await screen.findByRole('button', { name: 'P1' }));
    await expectClean();
    return view;
  };

  it('alt rând, „nou” și altă entitate întreabă', async () => {
    await open();
    type(field('property.field.name'), 'Scris');
    await expectAsks(
      () => press('P2'),
      'Scris',
      () => shown('Zonă'),
    );
    type(field('property.field.name'), 'Scris');
    await expectAsks(
      () => fireEvent.click(screen.getByRole('cell', { name: 'Talie' })),
      'Scris',
      () => shown('Talie'),
    );
    press('P2');
    await waitFor(() => expect(shown('Zonă')).toBe(true));
    type(field('property.field.name'), 'Scris');
    await expectAsks(
      () => press(t('property.new')),
      'Scris',
      () => !shown('Zonă'),
    );
    type(field('property.field.name'), 'Scris');
    await expectAsks(
      () => fireEvent.click(screen.getByRole('tab', { name: t('property.entity.Item', { count: 2 }) })),
      'Scris',
      () => screen.queryByText(t('org.selectNode')) !== null,
    );
  });

  it('proprietatea salvată rămâne deschisă: cu recitirea eșuată, a doua salvare pleacă de la versiunea nouă', async () => {
    const { client } = await open();
    type(field('property.field.name'), 'Prima');
    changeReads({ [definitionsPath]: fails });
    await expectSaveCycle(() => save());
    expect(lastBody()).toMatchObject({ name: 'Prima', rowVersion: 'V1' });
    await settle();
    expect(shown('Prima')).toBe(true);
    type(field('property.field.name'), 'A doua');
    await expectDirty();
    changeReads({ [definitionsPath]: [definition(1, 'Prima', { rowVersion: 'NOU' })] });
    await rereadAll(client);
    expect(shown('A doua')).toBe(true);
    await expectSaveCycle(() => save());
    expect(lastBody()).toMatchObject({ name: 'A doua', rowVersion: 'NOU' });
  });

  it('opțiunea adăugată la salvarea dinainte pleacă a doua oară cu id-ul ei', async () => {
    const { client } = await open([definition(1, 'Talie', { dataType: 5, options: [{ id: 5, code: 'S', label: 'Mică', isActive: true }] })]);
    press(t('property.option.add'));
    type(screen.getByLabelText(`${t('property.option.code')} 2`), 'M');
    type(screen.getByLabelText(`${t('property.option.label')} 2`), 'Medie');
    changeReads({ [definitionsPath]: fails });
    await expectSaveCycle(() => save());
    await settle();
    type(field('property.field.name'), 'Scris');
    changeReads({
      [definitionsPath]: [
        definition(1, 'Talie', {
          dataType: 5,
          rowVersion: 'NOU',
          options: [
            { id: 5, code: 'S', label: 'Mică', isActive: true },
            { id: 6, code: 'M', label: 'Medie', isActive: true },
          ],
        }),
      ],
    });
    await rereadAll(client);
    await expectSaveCycle(() => save());
    expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'NOU', options: [{ id: 5 }, { id: 6, code: 'M' }] });
  });

  it('opțiunea adăugată, nerecitită: a doua salvare o citește întâi, iar o recitire mai veche nu înlocuiește ce s-a salvat', async () => {
    const small = { id: 5, code: 'S', label: 'Mică', isActive: true };
    await open([definition(1, 'Talie', { dataType: 5, options: [small] })]);
    press(t('property.option.add'));
    type(screen.getByLabelText(`${t('property.option.code')} 2`), 'M');
    type(screen.getByLabelText(`${t('property.option.label')} 2`), 'Medie');
    changeReads({ [definitionsPath]: fails });
    await expectSaveCycle(() => save());
    await settle();
    type(field('property.field.name'), 'Scris');
    const sentBefore = calls().length;
    save();
    await screen.findByText(t('app.reloadError'), { selector: '.banner *, .banner' });
    expect(calls()).toHaveLength(sentBefore);
    await expectDirty();
    let answers = 0;
    changeReads({
      [definitionsPath]: () =>
        answers++ === 0
          ? [definition(1, 'Talie', { dataType: 5, rowVersion: 'NOU', options: [small, { id: 6, code: 'M', label: 'Medie', isActive: true }] })]
          : fails(),
    });
    save();
    await waitFor(() => expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'NOU', options: [{ id: 5 }, { id: 6, code: 'M' }] }));
    await settle();
    expect(shown('Scris')).toBe(true);
    await expectClean();
  });

  it('un coleg schimbă proprietatea: fișa neatinsă ia datele lui, cea începută pleacă cu versiunea veche', async () => {
    const { client } = await open();
    changeReads({ [definitionsPath]: [definition(1, 'Coleg', { rowVersion: 'V2' })] });
    await rereadAll(client);
    await screen.findByDisplayValue('Coleg');
    type(field('property.field.name'), 'Scris');
    changeReads({ [definitionsPath]: [definition(1, 'Iar coleg', { rowVersion: 'V3' })] });
    await rereadAll(client);
    expect(shown('Scris')).toBe(true);
    save();
    await waitFor(() => expect(lastBody()).toMatchObject({ name: 'Scris', rowVersion: 'V2' }));
  });

  it('proprietatea nouă se deschide după salvare odată cu datele ei', async () => {
    await open();
    press(t('property.new'));
    type(await screen.findByLabelText(t('property.field.code')), 'NOUA');
    type(field('property.field.name'), 'Nouă');
    changeReads({ [definitionsPath]: [definition(1, 'Talie'), definition(900, 'Nouă', { code: 'NOUA' })] });
    await expectSaveCycle(() => save());
    expect(calls().at(-1)).toBe(`POST ${definitionsPath}`);
    await waitFor(() => expect(screen.getByRole('button', { name: 'NOUA' })).toHaveAttribute('aria-current', 'true'));
    expect(shown('Nouă')).toBe(true);
  });
});

describe('sărbătorile legale', () => {
  const holidays = [{ holidayDate: '2027-01-01', name: 'Anul Nou' }];
  it('ziua începută e păzită; ștergerea altei zile și alt an nu o golesc', async () => {
    showScreen(<PublicHolidaysTab canSave />, { reads: { '/api/core/public-holidays': holidays } });
    await screen.findByText('Anul Nou');
    await expectClean();
    type(field('holiday.date'), '2027-05-01');
    type(screen.getAllByRole('textbox')[1] as HTMLElement, 'Ziua Muncii');
    await expectDirty();
    press(t('holiday.deleteOf', { name: 'Anul Nou' }));
    await waitFor(() => expect(calls()).toEqual(['DELETE /api/core/public-holidays/{date}']));
    await settle();
    fireEvent.change(screen.getByRole('combobox'), { target: { value: String(new Date().getFullYear() + 1) } });
    noQuestion();
    expect(shown('Ziua Muncii')).toBe(true);
    await expectSaveCycle(() => press(t('holiday.add')));
    expect(lastBody()).toEqual({ holidayDate: '2027-05-01', name: 'Ziua Muncii' });
    await waitFor(() => expect(shown('Ziua Muncii')).toBe(false));
  });
});

const smtp = {
  host: 'mail.ro',
  port: 587,
  security: 1,
  userName: null,
  hasPassword: true,
  fromAddress: 'erp@mail.ro',
  fromName: null,
  replyTo: null,
  rowVersion: 'V1',
};
const anaf = { anafVatRegistryUrl: 'https://anaf.ro/unu', defaultAnafVatRegistryUrl: 'https://anaf.ro/implicit', rowVersion: 'V1' };
const days = { outboxDays: 60, idempotencyHours: 48, loginEventDays: 730, readNotificationDays: 90, reportAttachmentDays: 14 };
const retention = { ...days, defaults: days, rowVersion: 'V1' };
const settingsReads = { '/api/core/settings': anaf, '/api/core/settings/smtp': smtp, '/api/core/settings/retention': retention };

describe('setările instalării', () => {
  const open = async (answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<SettingsTab />, { reads: settingsReads, writes: answers });
    await screen.findByDisplayValue('mail.ro');
    await screen.findByDisplayValue('730');
    await screen.findByDisplayValue('https://anaf.ro/unu');
    await expectClean();
    return view;
  };

  it.each([
    [
      'adresa ANAF',
      '/api/core/settings',
      anaf,
      'anafVatRegistryUrl',
      () => field('settings.anaf.url'),
      0,
      ['https://anaf.ro/doi', 'https://anaf.ro/trei', 'https://anaf.ro/coleg'],
      '',
    ],
    ['emailul', '/api/core/settings/smtp', smtp, 'host', () => field('settings.smtp.host'), 1, ['doi.ro', 'trei.ro', 'coleg.ro'], ''],
    ['păstrarea datelor', '/api/core/settings/retention', retention, 'outboxDays', () => field('settings.retention.outboxDays'), 2, ['61', '62', '63'], 0],
  ] as const)(
    '%s: a doua salvare pleacă de la versiunea nouă, iar modificarea unui coleg nu se suprascrie',
    async (_, path, data, name, input, card, texts, kind) => {
      const [first, second, colleague] = texts;
      const value = (text: string) => (kind === 0 ? Number(text) : text);
      let count = 1;
      let sent: string = first;
      const { client } = await open({
        [path]: () => {
          count += 1;
          return { ...data, [name]: value(sent), rowVersion: `V${String(count)}` };
        },
      });
      type(input(), first);
      changeReads({ [path]: fails });
      await expectSaveCycle(() => save(card));
      expect(lastBody()).toMatchObject({ [name]: value(first), rowVersion: 'V1' });
      await rereadAll(client);
      expect(input()).toHaveValue(first);
      sent = second;
      type(input(), second);
      await expectSaveCycle(() => save(card));
      expect(lastBody()).toMatchObject({ [name]: value(second), rowVersion: 'V2' });

      changeReads({ [path]: { ...data, [name]: value(colleague), rowVersion: 'V9' } });
      await rereadAll(client);
      await waitFor(() => expect(input()).toHaveValue(colleague));
      type(input(), first);
      changeReads({ [path]: { ...data, [name]: value(second), rowVersion: 'V10' } });
      await rereadAll(client);
      expect(input()).toHaveValue(first);
      failWrites(true);
      save(card);
      await waitFor(() => expect(lastBody()).toMatchObject({ [name]: value(first), rowVersion: 'V9' }));
      await settle();
      // „Anulează” aduce datele colegului, fără întrebare.
      press(t('common.cancel'), card);
      noQuestion();
      await waitFor(() => expect(input()).toHaveValue(second));
      await expectClean();
    },
  );

  it('un coleg schimbă emailul cât aici e scrisă o parolă: salvarea pleacă cu versiunea veche', async () => {
    const { client } = await open();
    type(field('settings.smtp.password'), 'secret');
    changeReads({ '/api/core/settings/smtp': { ...smtp, rowVersion: 'V2' } });
    await rereadAll(client);
    expect(field('settings.smtp.password')).toHaveValue('secret');
    failWrites(true);
    save(1);
    await waitFor(() => expect(lastBody()).toMatchObject({ password: 'secret', rowVersion: 'V1' }));
  });

  it('parola scrisă se golește după salvare, iar rezultatul testului dinainte dispare', async () => {
    await open({ '/api/core/settings/smtp': { ...smtp, rowVersion: 'V2' }, '/api/core/settings/smtp/test': { to: 'eu@mail.ro', elapsedMilliseconds: 5 } });
    type(field('settings.smtp.testTo'), 'eu@mail.ro');
    await expectClean();
    press(t('settings.smtp.test'));
    const result = t('settings.smtp.testOk', { to: 'eu@mail.ro', ms: 5 });
    await screen.findByText(result);
    await settle();
    type(field('settings.smtp.password'), 'secret');
    await expectDirty();
    expect(screen.getByRole('button', { name: t('settings.smtp.test') })).toBeDisabled();
    await expectSaveCycle(() => save(1));
    expect(lastBody()).toMatchObject({ password: 'secret' });
    await waitFor(() => expect(field('settings.smtp.password')).toHaveValue(''));
    expect(screen.queryByText(result)).toBeNull();
    await expectClean();
  });
});

const job = (patch: object = {}) => ({
  id: 12,
  entityType: 'Partner',
  fileName: 'parteneri.xlsx',
  status: 1,
  anafCheck: true,
  totalRows: 2,
  validRows: 2,
  errorRows: 1,
  warningRows: 0,
  importedRows: 0,
  lastError: null,
  createdAt: '2026-12-20T08:00:00Z',
  createdByName: null,
  completedAt: null,
  rowVersion: 'V1',
  errors: [],
  warnings: [],
  ...patch,
});

describe('importul', () => {
  const choose = () => fireEvent.change(field('import.file'), { target: { files: [new File(['x'], 'parteneri.xlsx')] } });

  it('bifa ANAF e păzită, fișierul nu; raportul se deschide după validare fără întrebare', async () => {
    showScreen(<ImportTab />, { reads: { '/api/core/import/{id}': job() }, writes: { '/api/core/import/partners': job() } });
    choose();
    await expectClean();
    fireEvent.click(screen.getByRole('checkbox'));
    await expectDirty();
    fireEvent.click(screen.getByRole('radio', { name: t('import.entity.Item') }));
    await answerLeave(false);
    expect(screen.getByRole('checkbox')).not.toBeChecked();
    await expectSaveCycle(() => press(t('import.validate')));
    expect(lastBody()).toMatchObject({ fileName: 'parteneri.xlsx', anafCheck: false });
    await screen.findByText('parteneri.xlsx');
    noQuestion();
  });

  it('confirmarea blochează ecranul; importul oprit la jumătate își arată motivul', async () => {
    const notify = vi.spyOn(notifierMock.useNotifier(), 'notify').mockReturnValue(undefined);
    const answer = held();
    showScreen(<ImportTab />, {
      at: '/?import=12',
      reads: { '/api/core/import/{id}': job() },
      writes: { '/api/core/import/{id}/confirm': () => answer.gate.then(() => job({ status: 4, importedRows: 1, lastError: 'Oprit.' })) },
    });
    fireEvent.click(await screen.findByRole('button', { name: t('import.confirm', { count: '2' }) }));
    await expectLockedUntil(answer.open);
    await screen.findByText(t('import.partialText', { count: '1', error: 'Oprit.' }));
    // Motivul vine și ca notificare de eroare, nu ca reușită.
    expect(notify.mock.calls).toEqual([['Oprit.', 'error']]);
  });

  it('descărcările nu blochează ecranul', async () => {
    showScreen(<ImportTab />, { at: '/?import=12', reads: { '/api/core/import/{id}': job() } });
    const file = held();
    downloads.run = () => file.gate.then(() => undefined);
    const errors = await screen.findByRole('button', { name: t('import.downloadErrors', { count: '1' }) });
    fireEvent.click(errors);
    await settle();
    expect(screenLock.isLocked()).toBe(false);
    await act(async () => {
      await file.open();
    });
    press(t('import.new'));
    const template = await screen.findByRole('button', { name: t('import.template') });
    let asked = 0;
    downloads.run = () => {
      asked += 1;
      return new Promise<void>(() => undefined);
    };
    fireEvent.click(template);
    await settle();
    expect(asked).toBe(1);
    expect(screenLock.isLocked()).toBe(false);
  });
});

describe('acțiunile fără formular', () => {
  it('licența: ecranul e blocat cât se încarcă, iar același fișier se poate alege din nou', async () => {
    const license = {
      hasLicense: false,
      licenseId: null,
      modules: [],
      fiscalCodes: [],
      users: 1,
      posTerminals: 0,
      payrollEmployees: 0,
      validUntil: null,
      updatesUntil: null,
      state: 'Missing',
      clockBehind: false,
      history: [],
      activeUsers: 1,
      activeCompanies: 1,
    };
    const answer = held();
    showScreen(<LicenseTab />, { reads: { '/api/core/license': license }, writes: { '/api/core/license': () => answer.gate.then(() => license) } });
    const input = await screen.findByLabelText<HTMLInputElement>(t('license.file'));
    let value = 'C:\\fakepath\\a.lic';
    Object.defineProperty(input, 'value', { configurable: true, get: () => value, set: (next: string) => (value = next) });
    fireEvent.change(input, { target: { files: [new File(['x'], 'a.lic')] } });
    expect(value).toBe('');
    await expectLockedUntil(answer.open);
    expect(calls()).toEqual(['POST /api/core/license']);
  });

  it('mesajele eșuate se reiau cu ecranul blocat până la recitire', async () => {
    const answer = held();
    showScreen(<OutboxTab />, {
      reads: {
        '/api/core/outbox/summary': { pending: 0, failed: 1, processedLast24h: 0, averageProcessingMs: null, oldestPendingAt: null },
        '/api/core/outbox': { items: [], total: 0, eventTypes: [] },
      },
      writes: { '/api/core/outbox/retry': () => answer.gate.then(() => ({ retried: 1 })) },
    });
    const retry = await screen.findByRole('button', { name: t('outbox.retryAll') });
    await waitFor(() => expect(retry).toBeEnabled());
    fireEvent.click(retry);
    await expectLockedUntil(answer.open);
    expect(lastBody()).toEqual({ ids: null });
  });

  it('dublurile: unirea refuzată rămâne deschisă cu motivul, cea reușită se închide', async () => {
    const pair = { firstId: 1, firstName: 'Alfa', firstCode: 'A', secondId: 2, secondName: 'Beta', secondCode: 'B', reasons: '' };
    showScreen(<DuplicatesTab user={user} />, { reads: { '/api/core/duplicates/{entityType}': [pair] } });
    fireEvent.click(await screen.findByRole('button', { name: t('dup.keepFirst') }));
    failWrites(true);
    press(t('dup.mergeNow'));
    await screen.findByText(`${t('dup.refused')} Refuzat de server.`);
    failWrites(false);
    await settle();
    press(t('dup.mergeNow'));
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull());
    expect(writes.at(-1)).toEqual({ call: 'POST /api/core/duplicates/1/merge', body: { keepId: 1, removeId: 2 } });
    await settle();
    press(t('dup.notDuplicate'));
    await waitFor(() => expect(writes.at(-1)).toEqual({ call: 'POST /api/core/duplicates/1/ignore', body: { firstId: 1, secondId: 2 } }));
  });
});
