import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import type { ReactElement } from 'react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError } from '../api/problem';
import { screenLock } from '../components/screenLock';
import { unsavedChanges } from '../components/UnsavedChanges';
import { t } from '../i18n';
import { answerLeave, changeReads, expectClean, expectDirty, expectSaveCycle, held, noQuestion, showScreen, writes } from '../testing/formHarness';
import { expectStockGates, stockPermissions } from '../testing/stockRights';
import { CountDifferencesPage } from './CountDifferencesPage';
import { CountFinalizePage } from './CountFinalizePage';

// Stabilirea diferențelor nu pierde fără întrebare ce s-a scris pe linie și în pereche (UI-18, R236-4); finalizarea arată citirile eșuate.

const notify = vi.hoisted(() => vi.fn());
vi.mock('../api/client', async () => (await import('../testing/formHarness')).clientMock);
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));

beforeEach(() => notify.mockReset());
afterEach(() => unsavedChanges.clear());

const COUNT = '/api/inventory/counts/{id}';
const DIFFERENCES = `${COUNT}/differences`;
const SETTLEMENT = `${COUNT}/settlement`;
const SETTLE = `PUT ${DIFFERENCES}/{differenceId}`;
const type = (element: HTMLElement, value: string) => fireEvent.change(element, { target: { value } });
const field = (name: string) => screen.getByLabelText(name);
const press = (name: string) => {
  fireEvent.click(screen.getByRole('button', { name }));
};
const calls = () => writes.map((w) => w.call);
/** O acțiune la care s-a răspuns „Rămân” s-a încheiat: abia acum lipsa scrierilor dovedește ceva. */
const settled = () => waitFor(() => expect(screenLock.isLocked()).toBe(false));
const wait = () => act(() => new Promise((resolve) => setTimeout(resolve, 20)));
const broken = () => {
  throw new ApiError(500, { detail: 'Citirea a eșuat.' });
};

const difference = (id: number, diffQty: string, patch: object = {}) => ({
  id,
  itemVariantId: id,
  variantCode: `V${String(id)}`,
  variantName: `Articolul ${String(id)}`,
  lotCode: null,
  newLotCode: null,
  serialNo: null,
  bookQty: '10.000000',
  countedQty: '8.000000',
  diffQty,
  unitCost: '5.00',
  diffValue: '-10.00',
  isForeignSerial: false,
  shrinkageQty: '0.000000',
  compensatedQty: '0.000000',
  lotCorrectionQty: '0.000000',
  chargeableQty: '0.000000',
  nonChargeableQty: '0.000000',
  nonChargeableReason: null,
  replacementPrice: '5.000000',
  unsettledQty: diffQty.startsWith('-') ? '2.000000' : '0.000000',
  isDepreciationProposal: false,
  rowVersion: 'A',
  ...patch,
});
const summary = {
  unsettledLines: 0,
  plusValue: '10.00',
  minusValue: '10.00',
  shrinkageValue: '0.00',
  needsApproval: true,
  approvedAt: null,
  approvalThreshold: '0',
};
const pair = {
  id: 5,
  kind: 1,
  minusVariantCode: 'V1',
  plusVariantCode: 'V3',
  confusableGroupCode: 'G',
  qty: '1.000000',
  valueDiff: '0.00',
  isProposed: true,
};
const settlement = { summary, shrinkage: [], pairs: [pair], imputations: [] };
const count = (id: number, status: number) => ({
  id,
  number: `INV-${String(id)}`,
  warehouseCode: 'MAG',
  status,
  rowVersion: `v${String(id)}`,
  referenceAt: null,
  commission: [],
  lists: [],
  minutesFileId: 1,
  differenceNumber: null,
  accountingDate: null,
});
type Init = { params: { path: { id: number }; query: { nonZeroOnly: boolean } } };
const lines = [difference(1, '-2.000000'), difference(2, '-2.000000'), difference(3, '2.000000')];
const withZero = [...lines, difference(4, '0.000000')];

const row = (code: string) => screen.getByRole('cell', { name: new RegExp(`^${code}`) });

describe('stabilirea diferențelor', () => {
  const open = async (status = 3, answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<CountDifferencesPage />, {
      permissions: stockPermissions,
      reads: {
        '/api/inventory/counts': [count(1, status), count(2, status)],
        [COUNT]: (init: Init) => count(init.params.path.id, status),
        [DIFFERENCES]: (init: Init) => (init.params.path.id === 2 ? [difference(9, '-2.000000')] : init.params.query.nonZeroOnly ? lines : withZero),
        [SETTLEMENT]: settlement,
        '/api/core/employees': { items: [{ id: 3, firstName: 'Dan', lastName: 'Albu' }] },
      },
      writes: { [`${SETTLEMENT}/propose`]: { lotCorrections: 1, compensations: 1, shrinkageLines: 0, unsettledLines: 0 }, ...answers },
      at: '/?count=1',
    });
    await waitFor(() => expect(row('V1')).toBeInTheDocument());
    await waitFor(() => expect(view.client.isFetching()).toBe(0));
    return view;
  };
  const openLine = async (code = 'V1') => {
    fireEvent.click(row(code));
    await screen.findByRole('heading', { name: code });
    await expectClean();
  };
  const shrinkage = () => field(t('inv.count.mode.shrinkage'));
  const chargeable = () => field(t('inv.count.mode.chargeable'));
  const reason = () => field(t('inv.diff.nonChargeableReason'));
  const percent = () => field(t('inv.diff.depreciationPct'));
  const pairQty = () => field(t('inv.prop.qty'));
  const pickDan = async () => {
    fireEvent.click(screen.getByRole('button', { name: t('inv.doc.find') }));
    fireEvent.click(await screen.findByRole('button', { name: 'Dan Albu' }));
  };
  /** Linia 1 cu alte valori pe server, după o salvare sau o modificare a altcuiva. */
  const reread = (patch: object) => ({ [DIFFERENCES]: [difference(1, '-2.000000', patch), ...withZero.slice(1)] });

  it('stabilirea unei linii se încheie numai cu salvarea reușită', async () => {
    await open();
    await openLine();
    type(shrinkage(), '1');
    await expectSaveCycle(() => press(t('common.save')));
    expect(calls()).toEqual([SETTLE, SETTLE]);
    expect(writes[1]?.body).toMatchObject({ id: 1, shrinkageQty: '1', replacementPrice: '5', imputations: [], rowVersion: 'A' });
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.diff.settled')));
  });

  it('prețul și cantitățile de peste o mie, neatinse, se trimit la valoarea de pe server', async () => {
    await open();
    changeReads(reread({ replacementPrice: '1500.000000', chargeableQty: '1234.500000', rowVersion: 'B' }));
    await openLine();
    press(t('inv.diff.nonZeroOnly'));
    press(t('inv.diff.nonZeroOnly'));
    await waitFor(() => expect(field(t('inv.diff.replacementPrice'))).toHaveValue('1500'));
    expect(chargeable()).toHaveValue('1234,5');
    press(t('common.save'));
    await waitFor(() => expect(writes[0]?.body).toMatchObject({ replacementPrice: '1500', chargeableQty: '1234.5' }));
  });

  it('persoana aleasă e o modificare, se trimite, iar după salvare rămâne nealeasă', async () => {
    await open();
    await openLine();
    await pickDan();
    await expectDirty();
    type(chargeable(), '2');
    changeReads(reread({ chargeableQty: '2.000000', rowVersion: 'NOU' }));
    press(t('common.save'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.diff.settled')));
    expect(writes[0]?.body).toMatchObject({ chargeableQty: '2', imputations: [{ employeeId: 3, partnerId: null, sharePct: '100' }] });
    expect(screen.queryByRole('button', { name: 'Dan Albu' })).toBeNull();
    expect(chargeable()).toHaveValue('2');
    await expectClean();
  });

  it('salvarea stabilirii păstrează deprecierea începută, iar a doua salvare are versiunea nouă', async () => {
    await open();
    await openLine();
    type(shrinkage(), '1');
    type(percent(), '10');
    changeReads(reread({ shrinkageQty: '1.000000', rowVersion: 'NOU' }));
    press(t('common.save'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.diff.settled')));
    await settled();
    expect(percent()).toHaveValue('10');
    expect(unsavedChanges.any()).toBe(true);
    type(shrinkage(), '2');
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ shrinkageQty: '2', rowVersion: 'NOU' });
  });

  it('versiunea întoarsă de salvare ajunge în a doua și când recitirea a eșuat', async () => {
    await open();
    await openLine();
    type(shrinkage(), '1');
    changeReads({ [DIFFERENCES]: broken });
    press(t('common.save'));
    await expectClean();
    await settled();
    expect(shrinkage()).toHaveValue('1');
    type(shrinkage(), '2');
    await expectDirty();
    press(t('common.save'));
    await waitFor(() => expect(writes).toHaveLength(2));
    expect(writes[1]?.body).toMatchObject({ shrinkageQty: '2', rowVersion: 'NOU' });
  });

  it('propunerea de depreciere păstrează stabilirea începută, care pleacă apoi cu versiunea recitită', async () => {
    await open();
    await openLine();
    type(shrinkage(), '1');
    type(percent(), '10');
    type(field(t('inv.diff.depreciationReason')), 'Expiră');
    changeReads(reread({ isDepreciationProposal: true, rowVersion: 'B' }));
    press(t('inv.diff.proposeDepreciation'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.diff.depreciationSaved')));
    await settled();
    expect(writes[0]?.body).toMatchObject({ isProposal: true, percent: '10', reason: 'Expiră' });
    expect(shrinkage()).toHaveValue('1');
    press(t('common.save'));
    await expectClean();
    expect(writes[1]?.body).toMatchObject({ shrinkageQty: '1', rowVersion: 'B' });
  });

  it('deprecierea singură se încheie cu salvarea ei, cu câmpurile golite', async () => {
    await open();
    await openLine('V3');
    type(percent(), '10');
    type(field(t('inv.diff.depreciationReason')), 'Expiră');
    await expectSaveCycle(() => press(t('inv.diff.proposeDepreciation')));
    expect(percent()).toHaveValue('');
  });

  it('o modificare a altcuiva peste câmpul scris oprește salvarea cu versiunea nouă', async () => {
    const { client } = await open();
    await openLine();
    type(reason(), 'Dosar 12');
    changeReads(reread({ nonChargeableReason: 'Dosar 9', shrinkageQty: '1.000000', rowVersion: 'B' }));
    await act(() => client.invalidateQueries());
    await wait();
    expect(shrinkage()).toHaveValue('1');
    expect(reason()).toHaveValue('Dosar 12');
    press(t('common.save'));
    await waitFor(() => expect(writes[0]?.body).toMatchObject({ rowVersion: 'A' }));
  });

  it('altă linie întreabă; „Renunț” deschide linia ei, cu valorile de pe server', async () => {
    await open();
    await openLine();
    type(shrinkage(), '1');
    await expectDirty();
    fireEvent.click(row('V1'));
    noQuestion();
    fireEvent.click(row('V2'));
    await answerLeave(false);
    expect(screen.getByRole('heading', { name: 'V1' })).toBeInTheDocument();
    expect(shrinkage()).toHaveValue('1');
    fireEvent.click(row('V2'));
    await answerLeave(true);
    expect(await screen.findByRole('heading', { name: 'V2' })).toBeInTheDocument();
    expect(shrinkage()).toHaveValue('0');
    await wait();
    await expectClean();
  });

  it('alt inventar întreabă; „Rămân” lasă linia deschisă, „Renunț” închide linia și golește perechea', async () => {
    const { router } = await open();
    await openLine();
    type(shrinkage(), '1');
    type(pairQty(), '7');
    await expectDirty();
    type(field(t('inv.count.choose')), '2');
    await answerLeave(false);
    expect(shrinkage()).toHaveValue('1');
    type(field(t('inv.count.choose')), '2');
    await answerLeave(true);
    await waitFor(() => expect(router.state.location.search).toBe('?count=2'));
    await waitFor(() => expect(row('V9')).toBeInTheDocument());
    expect(screen.getByText(t('inv.diff.select'))).toBeInTheDocument();
    expect(pairQty()).toHaveValue('');
    await wait();
    await expectClean();
    type(field(t('inv.count.choose')), '1');
    noQuestion();
    await waitFor(() => expect(row('V1')).toBeInTheDocument());
    expect(screen.getByText(t('inv.diff.select'))).toBeInTheDocument();
  });

  it('filtrul întreabă numai când scoate din listă linia cu modificări', async () => {
    await open();
    const filter = () => screen.getByRole('button', { name: t('inv.diff.nonZeroOnly') });
    await openLine();
    type(shrinkage(), '1');
    fireEvent.click(filter());
    noQuestion();
    await waitFor(() => expect(row('V4')).toBeInTheDocument());
    fireEvent.click(filter());
    noQuestion();
    expect(shrinkage()).toHaveValue('1');
    fireEvent.click(filter());
    await waitFor(() => expect(row('V4')).toBeInTheDocument());
    fireEvent.click(row('V4'));
    await answerLeave(true);
    await screen.findByRole('heading', { name: 'V4' });
    type(percent(), '10');
    await expectDirty();
    fireEvent.click(filter());
    await answerLeave(false);
    expect(filter()).toHaveAttribute('aria-pressed', 'false');
    expect(percent()).toHaveValue('10');
    fireEvent.click(filter());
    await answerLeave(true);
    await waitFor(() => expect(screen.getByText(t('inv.diff.select'))).toBeInTheDocument());
    expect(filter()).toHaveAttribute('aria-pressed', 'true');
    await wait();
    await expectClean();
  });

  it('o citire eșuată cu alt filtru arată eroarea și păstrează linia și perechea începute', async () => {
    await open();
    await openLine();
    type(shrinkage(), '1');
    type(field(t('inv.diff.minus')), '2');
    changeReads({ [DIFFERENCES]: broken });
    press(t('inv.diff.nonZeroOnly'));
    expect(await screen.findByRole('alert')).toHaveTextContent('Citirea a eșuat.');
    expect(shrinkage()).toHaveValue('1');
    expect(field(t('inv.diff.minus'))).toHaveValue('2');
    expect(unsavedChanges.any()).toBe(true);
  });

  it('perechea nouă are garda ei: altă linie nu întreabă de ea, plecarea de pe ecran da', async () => {
    const { router } = await open();
    type(field(t('inv.diff.minus')), '1');
    type(field(t('inv.diff.plus')), '3');
    type(pairQty(), '1');
    await expectDirty();
    fireEvent.click(row('V2'));
    noQuestion();
    expect(await screen.findByRole('heading', { name: 'V2' })).toBeInTheDocument();
    act(() => void router.navigate('/alt-ecran'));
    await answerLeave(false);
    expect(pairQty()).toHaveValue('1');
    await expectSaveCycle(() => press(t('inv.diff.addPair')));
    expect(writes[1]?.body).toMatchObject({ kind: 1, minusDifferenceId: 1, plusDifferenceId: 3, qty: '1' });
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.diff.pairSaved')));
  });

  it('linia aleasă pentru pereche, stabilită între timp, nu se mai trimite și nu mai e o modificare', async () => {
    const { client } = await open();
    type(field(t('inv.diff.minus')), '2');
    type(field(t('inv.diff.plus')), '3');
    await expectDirty();
    changeReads({ [DIFFERENCES]: [lines[0], { ...lines[1], unsettledQty: '0.000000' }, lines[2]] });
    await act(() => client.invalidateQueries());
    await waitFor(() => expect(field(t('inv.diff.minus'))).toHaveValue(''));
    type(pairQty(), '1');
    expect(screen.getByRole('button', { name: t('inv.diff.addPair') })).toBeDisabled();
    type(pairQty(), '');
    type(field(t('inv.diff.plus')), '');
    await expectClean();
  });

  it.each([
    ['inventarul', COUNT, count(2, 3)],
    ['stabilirea', SETTLEMENT, settlement],
  ])('cât se citește %s altui inventar, nicio acțiune nu pleacă de la cel dinainte', async (_what, path, answer) => {
    const { client } = await open();
    const { gate, open: release } = held();
    changeReads({ [path]: () => gate.then(() => answer) });
    type(field(t('inv.count.choose')), '2');
    await waitFor(() => expect(row('V9')).toBeInTheDocument());
    for (const name of [t('inv.diff.propose'), t('inv.diff.complete')]) {
      expect(screen.getByRole('button', { name })).toBeDisabled();
    }
    expect(screen.queryByRole('button', { name: t('inv.diff.refuse') })).toBeNull();
    await release();
    await waitFor(() => expect(client.isFetching()).toBe(0));
    await waitFor(() => expect(screen.getByRole('button', { name: t('inv.diff.propose') })).toBeEnabled());
    expect(screen.getByRole('button', { name: t('inv.diff.refuse') })).toBeInTheDocument();
  });

  it('stabilirea încheiată a altui inventar nu se redeschide și nu se aprobă cât se citește', async () => {
    await open(4);
    const { gate, open: release } = held();
    changeReads({ [COUNT]: () => gate.then(() => count(2, 4)) });
    type(field(t('inv.count.choose')), '2');
    await waitFor(() => expect(row('V9')).toBeInTheDocument());
    const actions = () => [t('inv.diff.reopen'), t('inv.diff.approve')].map((name) => screen.getByRole('button', { name }));
    actions().forEach((button) => expect(button).toBeDisabled());
    await release();
    await waitFor(() => actions().forEach((button) => expect(button).toBeEnabled()));
  });

  it('refuzul unei perechi propuse nu golește perechea în lucru și nici linia', async () => {
    await open();
    await openLine();
    type(shrinkage(), '1');
    type(pairQty(), '7');
    press(t('inv.diff.refuse'));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.diff.pairDeleted')));
    noQuestion();
    expect(calls()).toEqual([`DELETE ${SETTLEMENT}/pairs/{pairId}`]);
    expect(pairQty()).toHaveValue('7');
    expect(shrinkage()).toHaveValue('1');
    expect(unsavedChanges.any()).toBe(true);
  });

  it.each([
    ['inv.diff.propose', 'propose', 'linia'],
    ['inv.diff.complete', 'complete', 'perechea'],
  ] as const)('%s întreabă de ce e nesalvat; „Renunț” trimite și reia formularele', async (label, path, what) => {
    await open();
    await openLine();
    const input = what === 'linia' ? shrinkage : pairQty;
    // „1.500”, scriere ambiguă (R239), nu oprește acțiunea: după „Renunț” nu mai pleacă nicăieri.
    type(input(), '1.500');
    await expectDirty();
    press(t(label));
    await answerLeave(false);
    await settled();
    expect(writes).toEqual([]);
    expect(input()).toHaveValue('1.500');
    expect(notify).not.toHaveBeenCalled();
    press(t(label));
    await answerLeave(true);
    await waitFor(() => expect(calls()).toEqual([`POST ${SETTLEMENT}/${path}`]));
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t(path === 'propose' ? 'inv.diff.proposed' : 'inv.diff.completed')));
    await settled();
    expect(input()).toHaveValue(what === 'linia' ? '0' : '');
    await expectClean();
  });

  it('o propunere refuzată păstrează ce era scris, din nou păzit', async () => {
    await open(3, {
      [`${SETTLEMENT}/propose`]: () => {
        throw new ApiError(400, { detail: 'Cererea nu e validă.', errors: { Id: ['Numărarea nu e închisă.'] } });
      },
    });
    await openLine();
    type(shrinkage(), '1');
    press(t('inv.diff.propose'));
    await answerLeave(true);
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Numărarea nu e închisă.', 'error'));
    expect(shrinkage()).toHaveValue('1');
    await expectDirty();
  });

  it.each([
    ['inv.diff.reopen', `POST ${SETTLEMENT}/reopen`, 'inv.diff.reopened'],
    ['inv.diff.approve', `POST ${COUNT}/approve`, 'inv.diff.approved'],
  ] as const)('%s pleacă direct când nu e nimic nesalvat', async (label, call, done) => {
    await open(4);
    press(t(label));
    noQuestion();
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t(done)));
    expect(calls()).toEqual([call]);
  });

  it('inventarul sau stabilirea necitite se văd, cu reîncercare', async () => {
    const { client } = await open();
    changeReads({ [SETTLEMENT]: broken });
    await act(() => client.resetQueries({ queryKey: ['inventory', 'counts', 'settlement'] }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Citirea a eșuat.');
    changeReads({ [SETTLEMENT]: settlement });
    press(t('app.retry'));
    expect(await screen.findByText(t('inv.diff.pairsTitle'))).toBeInTheDocument();
    expect(screen.queryByRole('alert')).toBeNull();
  });
});

describe('finalizarea inventarului', () => {
  const open = async (answers: Readonly<Record<string, unknown>> = {}) => {
    const view = showScreen(<CountFinalizePage />, {
      permissions: stockPermissions,
      reads: {
        '/api/inventory/counts': [count(1, 4)],
        [COUNT]: count(1, 4),
        [DIFFERENCES]: lines,
        [SETTLEMENT]: { ...settlement, summary: { ...summary, needsApproval: false } },
      },
      writes: answers,
      at: '/?count=1',
    });
    await screen.findByText(t('inv.fin.checks'));
    return view;
  };

  it('finalizarea anunță avertismentul serverului, apoi reușita', async () => {
    await open({ [`${COUNT}/finalize`]: { warning: 'Perioada se închide azi.' } });
    press(t('inv.fin.finalize'));
    await waitFor(() => expect(notify.mock.calls).toEqual([['Perioada se închide azi.'], [t('inv.fin.done')]]));
    expect(calls()).toEqual([`POST ${COUNT}/finalize`]);
  });

  it('procesul-verbal atașat și refuzul lui, cu eroarea pe câmp', async () => {
    let refused = true;
    await open({
      [`${COUNT}/documents`]: () => {
        if (refused) throw new ApiError(400, { detail: 'Cererea nu e validă.', errors: { FileBase64: ['Fișierul e gol.'] } });
        return { id: 1 };
      },
    });
    const attach = () => {
      const file = new File(['x'], 'pv.pdf', { type: 'application/pdf' });
      fireEvent.change(field(t('inv.fin.attachMinutes')), { target: { files: [file] } });
    };
    attach();
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith('Fișierul e gol.', 'error'));
    await settled();
    refused = false;
    attach();
    await waitFor(() => expect(notify).toHaveBeenLastCalledWith(t('inv.count.attached')));
  });

  it.each([
    ['inventarele', '/api/inventory/counts', 'list'],
    ['inventarul', COUNT, 'detail'],
    ['stabilirea', SETTLEMENT, 'settlement'],
    ['diferențele', DIFFERENCES, 'differences'],
  ])('%s necitite se văd, cu reîncercare', async (_name, path, key) => {
    const { client } = await open();
    changeReads({ [path]: broken });
    await act(() => client.resetQueries({ queryKey: ['inventory', 'counts', key] }));
    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Citirea a eșuat.');
    expect(within(alert).getByRole('button', { name: t('app.retry') })).toBeInTheDocument();
  });
});

describe('drepturile stabilirii și ale finalizării', () => {
  const open = async (element: ReactElement, status: number, needsApproval: boolean) => {
    const { client } = showScreen(element, {
      permissions: stockPermissions,
      reads: {
        '/api/inventory/counts': [count(1, status)],
        [COUNT]: count(1, status),
        [DIFFERENCES]: lines,
        [SETTLEMENT]: { ...settlement, summary: { ...summary, needsApproval, approvedAt: null } },
        '/api/core/employees': { items: [] },
      },
      at: '/?count=1',
    });
    await waitFor(() => expect(client.isFetching()).toBe(0));
  };

  it('diferențele: propunerea și încheierea cer dreptul de stabilire, aprobarea pe al ei', async () => {
    await expectStockGates(() => open(<CountDifferencesPage />, 3, true), {
      [t('inv.diff.propose')]: 'Count.Settle',
      [t('inv.diff.complete')]: 'Count.Settle',
    });
    await expectStockGates(() => open(<CountDifferencesPage />, 4, true), {
      [t('inv.diff.reopen')]: 'Count.Settle',
      [t('inv.diff.approve')]: 'Count.Approve',
    });
  });

  it('fără dreptul de stabilire, linia aleasă se vede numai de citit', async () => {
    const { client } = showScreen(<CountDifferencesPage />, {
      permissions: [],
      reads: { '/api/inventory/counts': [count(1, 3)], [COUNT]: count(1, 3), [DIFFERENCES]: lines, [SETTLEMENT]: settlement },
      at: '/?count=1',
    });
    await screen.findByRole('cell', { name: /^V1/ });
    await waitFor(() => expect(client.isFetching()).toBe(0));
    fireEvent.click(row('V1'));
    expect(await screen.findByRole('heading', { name: /V1/ })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: t('common.save') })).toBeNull();
  });

  it('finalizarea și procesul-verbal semnat au drepturi diferite', async () => {
    await expectStockGates(() => open(<CountFinalizePage />, 4, false), {
      [t('inv.fin.finalize')]: 'Count.Finalize',
      [t('inv.fin.attachMinutes')]: 'Count.Manage',
    });
  });
});
