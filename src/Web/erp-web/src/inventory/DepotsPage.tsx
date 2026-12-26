import { useState } from 'react';
import { useOutletContext } from 'react-router';
import type { CurrentUser } from '../api/session';
import { t } from '../i18n';
import { inventoryApi, inventoryKeys, StockLevel, useDepots, useWarehouses, type DepotItem } from './inventoryApi';
import { LoadError } from '../components/LoadError';
import { useDraftGuard } from '../components/useDraftGuard';
import { useToastAction } from '../components/useServerAction';

const levelLabel = (level: number) => t(level === StockLevel.Depot ? 'inv.level.depot' : 'inv.level.warehouse');
const sourceLabel = (source: number) => t(source === 3 ? 'inv.level.fromLocation' : source === 2 ? 'inv.level.fromBranch' : 'inv.level.fromCompany');

/**
 * Stocuri › Depozite (02.05, S1 3.8; macheta s1-05): nivelul de evidenta al firmei si al fiecarei locatii (cu sursa lui), depozitele din
 * locatiile cu nivelul „depozit”, gestiunile din fiecare depozit si gestiunea implicita.
 */
export function DepotsPage() {
  const user = useOutletContext<CurrentUser>();
  const depots = useDepots();
  const warehouses = useWarehouses('');
  const { run } = useToastAction(inventoryKeys.all);
  const canManage = user.permissions.includes('Inv.Warehouse.Manage');
  const canSettings = user.permissions.includes('Inv.Settings.Manage');
  const [code, setCode] = useState('');
  const [name, setName] = useState('');
  const [location, setLocation] = useState('');
  const depotLocations = (depots.data?.locations ?? []).filter((l) => l.level === StockLevel.Depot);
  // Locația trecută între timp pe nivelul „gestiune” nu mai e în listă: alegerea ei nu se mai vede, deci nu mai e alegere.
  const place = depotLocations.some((l) => String(l.id) === location) ? location : '';
  const guard = useDraftGuard([code, name, place]);

  if (depots.data === undefined) {
    return depots.isError ? (
      <div className="page">
        <LoadError message={depots.error.message} onRetry={() => void depots.refetch()} />
      </div>
    ) : (
      <div className="page" role="status">
        {t('app.loading')}
      </div>
    );
  }
  const data = depots.data;
  const candidates = (warehouses.data?.warehouses ?? []).filter((w) => w.isActive && w.locationId == null && (w.kind === 1 || w.kind === 2 || w.kind === 4));

  return (
    <div className="page wide">
      <div className="crumb">
        {t('module.Inventory')} › {t('menu.depots')}
      </div>
      <div className="head">
        <div>
          <h1>{t('inv.depots.title')}</h1>
          <div className="sub2">{t('inv.depots.subtitle')}</div>
        </div>
      </div>

      <section className="card" aria-label={t('inv.level.title')}>
        <h2>{t('inv.level.title')}</h2>
        <p>
          {t('inv.level.company')}: <strong>{levelLabel(data.companyLevel)}</strong>
        </p>
        <table className="inline-table">
          <thead>
            <tr>
              <th scope="col">{t('inv.field.location')}</th>
              <th scope="col">{t('inv.level.label')}</th>
              <th scope="col">{t('inv.level.source')}</th>
              {canSettings && (
                <th scope="col">
                  <span className="sr-only">{t('inv.level.change')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {data.locations.map((l) => (
              <tr key={l.id}>
                <td>{`${l.code} · ${l.name}`}</td>
                <td>{levelLabel(l.level)}</td>
                <td className="small">{sourceLabel(l.source)}</td>
                {canSettings && (
                  <td>
                    <button
                      type="button"
                      className="btn ghost small"
                      onClick={() =>
                        void run(
                          () =>
                            inventoryApi.setStockLevel({
                              branchId: null,
                              locationId: l.id,
                              level: l.level === StockLevel.Depot ? StockLevel.Warehouse : StockLevel.Depot,
                            }),
                          'common.saved',
                        )
                      }
                    >
                      {l.level === StockLevel.Depot ? t('inv.level.toWarehouse') : t('inv.level.toDepot')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
        <p className="muted small">{t('inv.level.hint')}</p>
      </section>

      <section className="card" aria-label={t('inv.depots.title')}>
        <h2>{t('inv.depots.list')}</h2>
        {data.depots.length === 0 && <p className="muted">{t('inv.depots.empty')}</p>}
        {canManage && warehouses.isError && warehouses.data === undefined && (
          <LoadError message={warehouses.error.message} onRetry={() => void warehouses.refetch()} />
        )}
        {data.depots.map((d) => (
          <DepotCard key={d.id} depot={d} candidates={candidates} canManage={canManage} run={run} />
        ))}
        {/* Un depozit început rămâne pe ecran și după ce ultima locație trece pe nivelul „gestiune”. */}
        {canManage && (depotLocations.length > 0 || code !== '' || name !== '') && (
          <div className="chips-row">
            <input
              className="cell-input"
              placeholder={t('inv.field.code')}
              aria-label={t('inv.field.code')}
              value={code}
              onChange={(e) => setCode(e.target.value.toUpperCase())}
            />
            <input
              className="cell-input"
              placeholder={t('inv.field.name')}
              aria-label={t('inv.field.name')}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
            <select className="chip" aria-label={t('inv.field.location')} value={place} onChange={(e) => setLocation(e.target.value)}>
              <option value="">{t('inv.field.location')}</option>
              {depotLocations.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </select>
            <button
              type="button"
              className="btn primary"
              disabled={code.trim() === '' || name.trim() === '' || place === ''}
              onClick={() =>
                void run(
                  () =>
                    inventoryApi.saveDepot({
                      id: null,
                      code: code.trim(),
                      name: name.trim(),
                      locationId: Number(place),
                      defaultWarehouseId: null,
                      isActive: true,
                      rowVersion: null,
                    }),
                  'common.saved',
                  () => {
                    setCode('');
                    setName('');
                    guard.markClean();
                  },
                )
              }
            >
              {t('inv.depots.new')}
            </button>
          </div>
        )}
        <p className="muted small">{t('inv.depots.hint')}</p>
      </section>
    </div>
  );
}

function DepotCard({
  depot,
  candidates,
  canManage,
  run,
}: {
  readonly depot: DepotItem;
  readonly candidates: readonly { readonly id: number; readonly code: string; readonly name: string }[];
  readonly canManage: boolean;
  readonly run: ReturnType<typeof useToastAction>['run'];
}) {
  const [adding, setAdding] = useState('');
  const inDepot = new Set(depot.warehouses.map((w) => w.id));
  const options = candidates.filter((c) => !inDepot.has(c.id));
  // Gestiunea pusă între timp în alt depozit nu mai e în listă: alegerea ei nu se mai vede, deci nu mai e alegere.
  const chosen = options.some((c) => String(c.id) === adding) ? adding : '';
  const guard = useDraftGuard(chosen);
  return (
    <div className="banner dashed">
      <strong>{`${depot.code} · ${depot.name}`}</strong> <span className="muted">{depot.locationName}</span>{' '}
      {depot.isBlocked && <span className="pill warn">{t('inv.blocked')}</span>}{' '}
      <span className={depot.isActive ? 'pill ok' : 'pill off'}>{depot.isActive ? t('common.active') : t('common.inactive')}</span>
      <ul>
        {depot.warehouses.map((w) => (
          <li key={w.id}>
            {`${w.code} · ${w.name}`}
            {w.id === depot.defaultWarehouseId && <span className="pill ok">{t('inv.depots.default')}</span>}
            {canManage && w.id !== depot.defaultWarehouseId && (
              <>
                {' '}
                <button
                  type="button"
                  className="btn ghost small"
                  onClick={() =>
                    void run(
                      () =>
                        inventoryApi.saveDepot({
                          id: depot.id,
                          code: depot.code,
                          name: depot.name,
                          locationId: depot.locationId,
                          defaultWarehouseId: w.id,
                          isActive: depot.isActive,
                          rowVersion: depot.rowVersion,
                        }),
                      'common.saved',
                    )
                  }
                >
                  {t('inv.depots.makeDefault')}
                </button>
                <button
                  type="button"
                  className="btn ghost small"
                  onClick={() => void run(() => inventoryApi.setDepotWarehouse(depot.id, w.id, false), 'common.saved')}
                >
                  {t('inv.depots.remove')}
                </button>
              </>
            )}
          </li>
        ))}
      </ul>
      {canManage && (
        <div className="chips-row">
          <select className="chip" aria-label={t('inv.depots.addWarehouse')} value={chosen} onChange={(e) => setAdding(e.target.value)}>
            <option value="">{t('inv.depots.addWarehouse')}</option>
            {options.map((c) => (
              <option key={c.id} value={c.id}>{`${c.code} · ${c.name}`}</option>
            ))}
          </select>
          <button
            type="button"
            className="btn ghost"
            disabled={chosen === ''}
            onClick={() =>
              void run(
                () => inventoryApi.setDepotWarehouse(depot.id, Number(chosen), true),
                'common.saved',
                () => {
                  setAdding('');
                  guard.markClean();
                },
              )
            }
          >
            {t('inv.depots.add')}
          </button>
        </div>
      )}
    </div>
  );
}
