import { describe, expect, it } from 'vitest';
import { todoItems, type FixedAssetDashboard } from './FixedAssetDashboardPage';

// Lista „De făcut” din tabloul de bord (m7-07, pasul M7.7a): rândurile cu zero nu apar, coada de preluat lipsește fără dreptul de preluare.

const todo = (over: Partial<FixedAssetDashboard['todo']>): FixedAssetDashboard['todo'] => ({
  pendingIntakes: null,
  awaitingCommissioning: 0,
  unconfirmedTransfers: 0,
  unconfirmedInUse: 0,
  openHandovers: 0,
  warrantiesExpiring: 0,
  fullyDepreciated: 0,
  openCountNumber: null,
  openCountId: null,
  contractsExpiring: 0,
  ...over,
});

describe('tabloul de bord al mijloacelor fixe', () => {
  it('arată numai sarcinile cu ceva de făcut, în ordinea machetei, cu legăturile spre ecrane', () => {
    const items = todoItems(todo({ pendingIntakes: 3, warrantiesExpiring: 2, awaitingCommissioning: 1 }));
    expect(items.map((i) => [i.key, i.count])).toEqual([
      ['fa.dash.todo.pendingIntakes', 3],
      ['fa.dash.todo.awaitingCommissioning', 1],
      ['fa.dash.todo.warranties', 2],
    ]);
    expect(items[0]?.to).toBe('/mijloace-fixe/de-preluat');
  });

  it('fiecare rând deschide ecranul filtrat pe ce numără (plan 5.1, E9)', () => {
    const items = todoItems(
      todo({ awaitingCommissioning: 1, unconfirmedTransfers: 1, unconfirmedInUse: 1, openHandovers: 1, warrantiesExpiring: 1, contractsExpiring: 1 }),
    );
    expect(items.map((i) => i.to)).toEqual([
      '/mijloace-fixe/rapoarte?raport=without-commissioning&vechime=30',
      '/mijloace-fixe/bonuri-miscare?neconfirmate=1',
      '/mijloace-fixe/fisa-folosinta?neconfirmate=1',
      '/mijloace-fixe/predari-plecare?deschise=1',
      '/mijloace-fixe/rapoarte?raport=warranty-expiring&zile=90',
      '/mijloace-fixe/bunuri-terti?expira=1',
    ]);
  });

  it('fără dreptul de preluare (null) și fără sarcini lista e goală', () => {
    expect(todoItems(todo({}))).toEqual([]);
  });
});
