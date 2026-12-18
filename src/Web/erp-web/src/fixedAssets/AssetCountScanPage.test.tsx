import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AssetCountScanPage } from './AssetCountScanPage';
import { newScan, readQueue, scanApi, writeQueue, type QueuedScan, type ScanLine, type ScanList, type ScanScope } from './scanApi';

const notify = vi.hoisted(() => vi.fn());
vi.mock('../components/Notifier', () => ({ useNotifier: () => ({ notify }) }));
vi.mock('../components/BarcodeCamera', () => ({ BarcodeCamera: () => null }));

const line = (id: number, labelCode: string, expectedLocationId: number): ScanLine => ({
  id,
  lineKind: 1,
  labelCode,
  name: 'Stivuitor',
  expectedLocationId,
  expectedLocationName: 'Hala',
  expectedQuantity: '1',
  checkMode: 1,
  isConserved: false,
  foundQuantity: null,
  foundLocationId: null,
  condition: null,
  scannedAt: null,
  serialNumber: null,
  labelRenewal: false,
});

const place: ScanScope = {
  assetCountId: 5,
  number: 'INV-000001',
  countDate: '2026-12-17',
  locationId: 10,
  locationCode: 'DEP',
  locationName: 'Depozit',
  committeeNo: 1,
  committeeName: 'Comisia centrală',
  expected: 1,
  found: 0,
  finishedAt: null,
};

const list = { header: { assetCountId: 5, locationId: 10 }, lines: [line(1, 'MF 1', 10), line(2, 'MF 2', 11)], extras: [] } as unknown as ScanList;

/** Pagina de scanare, cu locația „DEP” aleasă. */
function openPlace() {
  const client = new QueryClient({ defaultOptions: { queries: { staleTime: Infinity, retry: false } } });
  client.setQueryData(['fa', 'count-scan', 'scope'], [place]);
  render(
    <QueryClientProvider client={client}>
      <AssetCountScanPage />
    </QueryClientProvider>,
  );
  fireEvent.click(screen.getByRole('button', { name: 'DEP · Depozit' }));
}

/** Pagina cu locația aleasă și lista locației încă pe drum; `arrive` o livrează. */
async function openBeforeTheList(): Promise<(value: ScanList) => Promise<void>> {
  const waiting: ((value: ScanList) => void)[] = [];
  vi.spyOn(scanApi, 'list').mockImplementation(
    () =>
      new Promise<ScanList>((resolve) => {
        waiting.push(resolve);
      }),
  );
  openPlace();
  await vi.waitFor(() => expect(waiting).toHaveLength(1));
  return async (value) =>
    act(async () => {
      for (const resolve of waiting.splice(0)) resolve(value);
      await Promise.resolve();
    });
}

function scan(code: string) {
  fireEvent.change(screen.getByLabelText('Cod scanat sau tastat'), { target: { value: code } });
  fireEvent.click(screen.getByRole('button', { name: 'Scanează' }));
}

/** De câte ori a apărut un mesaj. */
const said = (message: string) => notify.mock.calls.filter(([text]) => text === message).length;

/** Serverul confirmă scanările: „MF 2” e din altă locație, „NECUNOSCUT” nu e pe nicio listă, restul găsite; `duplicate` = le avea deja (retrimitere). */
function answer(scans: readonly QueuedScan[], duplicate: boolean): Awaited<ReturnType<typeof scanApi.send>> {
  return {
    data: scans.map((q) => ({
      scanId: q.scanId,
      duplicate,
      resultKind: q.code === 'MF 2' ? 2 : q.code === 'NECUNOSCUT' ? 3 : 1,
      code: q.code,
      labelCode: q.code,
      expectedLocationName: 'Hala',
      alreadyFoundCommitteeNo: null,
    })),
    response: new Response(null, { status: 200 }),
  } as unknown as Awaited<ReturnType<typeof scanApi.send>>;
}

function serverAnswers(duplicate: boolean) {
  vi.mocked(scanApi.send).mockImplementation((_, scans) => Promise.resolve(answer(scans, duplicate)));
}

describe('scanarea înainte ca lista locației să sosească', () => {
  beforeEach(() => {
    localStorage.clear();
    notify.mockReset();
    vi.restoreAllMocks();
    // Fără trimitere la server: coada rămâne, ca fără rețea.
    vi.spyOn(scanApi, 'send').mockRejectedValue(new TypeError('Failed to fetch'));
  });

  it('spune imediat că scanarea e reținută, apoi „găsit” când sosește lista', async () => {
    const arrive = await openBeforeTheList();
    scan('MF 1');
    expect(notify.mock.calls).toEqual([['MF 1: scanat; se verifică imediat ce sosește lista locației.']]);
    expect(readQueue().map((q) => q.code)).toEqual(['MF 1']);

    await arrive(list);
    expect(notify.mock.calls.slice(1)).toEqual([['MF 1: găsit.']]);
    expect(screen.getByText('1 / 1 găsite')).toBeInTheDocument();
  });

  it('spune că bunul e din altă locație sau că nu e pe listă', async () => {
    const arrive = await openBeforeTheList();
    scan('MF 2');
    scan('NECUNOSCUT');
    await arrive(list);
    expect(notify.mock.calls.slice(2)).toEqual([
      ['MF 2: găsit în alt loc (era în Hala); se propune un bon de mișcare.'],
      ['NECUNOSCUT: nu e pe lista locației; se verifică la trimitere.'],
    ]);
  });

  it('cu rețea, spune rezultatul o singură dată, oricâte liste sosesc după aceea', async () => {
    serverAnswers(false);
    const arrive = await openBeforeTheList();
    scan('MF 1');
    scan('MF 2');
    await vi.waitFor(() => expect(readQueue().map((q) => q.code)).toEqual(['MF 2']));
    // Prima listă și cea cerută după trimitere sosesc împreună, apoi încă una, după a doua trimitere.
    await vi.waitFor(() => expect(scanApi.list).toHaveBeenCalledTimes(2));
    await arrive(list);
    expect(said('MF 1: găsit.')).toBe(1);

    fireEvent(window, new Event('online'));
    await vi.waitFor(() => expect(scanApi.list).toHaveBeenCalledTimes(3));
    await arrive(list);
    expect(readQueue()).toEqual([]);
    expect(said('MF 1: găsit.')).toBe(1);
  });

  it('nu repetă ce a anunțat serverul înaintea listei', async () => {
    serverAnswers(false);
    const arrive = await openBeforeTheList();
    scan('MF 2');
    await vi.waitFor(() => expect(scanApi.list).toHaveBeenCalledTimes(2));
    await arrive(list);
    expect(said('MF 2: găsit în alt loc (era în Hala); se propune un bon de mișcare.')).toBe(1);
  });

  it('spune rezultatul și când răspunsul primei trimiteri s-a pierdut (retrimitere)', async () => {
    serverAnswers(true);
    const arrive = await openBeforeTheList();
    scan('NECUNOSCUT');
    await vi.waitFor(() => expect(scanApi.list).toHaveBeenCalledTimes(2));
    await arrive(list);
    expect(said('NECUNOSCUT: eticheta nu există în evidență; linie extra, de identificat.')).toBe(1);
    expect(said('NECUNOSCUT: nu e pe lista locației; se verifică la trimitere.')).toBe(0);
  });

  it('nu spune „găsit” după ce serverul a refuzat scanarea', async () => {
    vi.mocked(scanApi.send).mockResolvedValue({
      error: { detail: 'Inventarul este închis.' },
      response: new Response(null, { status: 409 }),
    });
    const arrive = await openBeforeTheList();
    scan('MF 1');
    await vi.waitFor(() => expect(scanApi.list).toHaveBeenCalledTimes(2));
    await arrive(list);
    expect(notify.mock.calls.slice(1)).toEqual([['Inventarul este închis.', 'error']]);
  });
});

describe('trimiterea cozii (R136)', () => {
  /** Serverul răspunde numai când testul o cere: `answers[0]()` confirmă prima trimitere încă fără răspuns. */
  let answers: (() => void)[];

  beforeEach(() => {
    localStorage.clear();
    notify.mockReset();
    vi.restoreAllMocks();
    answers = [];
    vi.spyOn(scanApi, 'list').mockResolvedValue(list);
    vi.spyOn(scanApi, 'send').mockImplementation(
      (_, scans) =>
        new Promise((resolve) => {
          answers.push(() => resolve(answer(scans, false)));
        }),
    );
  });

  async function confirm() {
    await act(async () => {
      answers.shift()?.();
      await Promise.resolve();
    });
  }

  const sentCodes = () => vi.mocked(scanApi.send).mock.calls.map(([, scans]) => scans.map((q) => q.code));

  it('scanarea făcută cât timp pleacă cea dinainte pleacă imediat după ea', async () => {
    openPlace();
    await vi.waitFor(() => expect(scanApi.list).toHaveBeenCalledTimes(1));
    scan('MF 1');
    await vi.waitFor(() => expect(answers).toHaveLength(1));
    scan('MF 2');

    await confirm();
    await vi.waitFor(() => expect(sentCodes()).toEqual([['MF 1'], ['MF 2']]));
    await confirm();
    await vi.waitFor(() => expect(readQueue()).toEqual([]));
  });

  it('„Încheie locația” așteaptă și scanarea făcută în timpul trimiterii, fără să refuze ca offline', async () => {
    const finish = vi
      .spyOn(scanApi, 'finish')
      .mockResolvedValue({ assetCountId: 5, locationId: 10, finishedAt: '2026-12-18T10:00:00Z', found: 1, expected: 1, missing: 0 });
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    openPlace();
    await vi.waitFor(() => expect(scanApi.list).toHaveBeenCalledTimes(1));
    scan('MF 1');
    await vi.waitFor(() => expect(answers).toHaveLength(1));
    scan('MF 2');
    fireEvent.click(screen.getByRole('button', { name: 'Încheie locația' }));

    await confirm();
    await vi.waitFor(() => expect(answers).toHaveLength(1));
    expect(finish).not.toHaveBeenCalled();
    await confirm();
    await vi.waitFor(() => expect(finish).toHaveBeenCalledTimes(1));
    expect(said('Locația se poate încheia numai cu legătură la server, după trimiterea scanărilor din coadă.')).toBe(0);
  });
});

describe('lotul refuzat de server (R137)', () => {
  beforeEach(() => {
    localStorage.clear();
    notify.mockReset();
    vi.restoreAllMocks();
    vi.spyOn(scanApi, 'list').mockResolvedValue(list);
  });

  it('scoate din coadă numai scanarea refuzată și retrimite imediat restul lotului', async () => {
    const long = 'X'.repeat(41);
    writeQueue([newScan(5, 10, { code: 'MF 1' }), newScan(5, 10, { code: long }), newScan(5, 10, { code: 'MF 2' })]);
    vi.spyOn(scanApi, 'send')
      .mockResolvedValueOnce({
        error: { detail: 'Datele trimise nu sunt valide.', errors: { 'scans[1].code': ['Codul are cel mult 40 de caractere.'] } },
        response: new Response(null, { status: 400 }),
      })
      .mockImplementation((_, scans) => Promise.resolve(answer(scans, false)));
    openPlace();

    await vi.waitFor(() => expect(readQueue()).toEqual([]));
    expect(vi.mocked(scanApi.send).mock.calls.map(([, scans]) => scans.map((q) => q.code))).toEqual([
      ['MF 1', long, 'MF 2'],
      ['MF 1', 'MF 2'],
    ]);
    expect(notify).toHaveBeenCalledWith(`${long}: scanarea nu s-a salvat. Codul are cel mult 40 de caractere.`, 'error');
    expect(said('Datele trimise nu sunt valide.')).toBe(0);
  });

  it('refuzul întregului lot (inventar închis) îl scoate tot, cu mesajul serverului', async () => {
    writeQueue([newScan(5, 10, { code: 'MF 1' }), newScan(5, 10, { code: 'MF 2' })]);
    vi.spyOn(scanApi, 'send').mockResolvedValue({
      error: { detail: 'Inventarul este închis.' },
      response: new Response(null, { status: 409 }),
    });
    openPlace();

    await vi.waitFor(() => expect(readQueue()).toEqual([]));
    expect(scanApi.send).toHaveBeenCalledTimes(1);
    expect(said('Inventarul este închis.')).toBe(1);
  });
});
