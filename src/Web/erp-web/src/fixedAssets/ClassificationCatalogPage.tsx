import { useMemo, useState } from 'react';
import { LoadError } from '../components/LoadError';
import { formatDate } from '../format/date';
import { t, type TextKey } from '../i18n';
import { allowedTaxMethods, filterCatalog, lifeRange, useAssetGroups, useClassifications, type ClassificationNode } from './fixedAssetsApi';

/** Nodurile vizibile: cu cautare, toate potrivirile si parintii lor; fara, doar copiii nodurilor deschise. */
export function visibleNodes(nodes: readonly ClassificationNode[], search: string, open: ReadonlySet<number>): readonly ClassificationNode[] {
  if (search.trim() !== '') {
    return filterCatalog(nodes, search);
  }
  const shown = new Set<number>();
  return nodes.filter((n) => {
    const visible = n.parentId == null || (open.has(n.parentId) && shown.has(n.parentId));
    if (visible) {
      shown.add(n.id);
    }
    return visible;
  });
}

/** Mijloace fixe › Clasificare › Catalog HG 2139/2004 (02.15 M1 3.4; macheta m1-02): arborele, clasa aleasa, grupele firmei care o folosesc. */
export function ClassificationCatalogPage() {
  const catalog = useClassifications();
  const groups = useAssetGroups();
  const [search, setSearch] = useState('');
  const [open, setOpen] = useState<ReadonlySet<number>>(new Set());
  const [selectedId, setSelectedId] = useState<number | undefined>();
  const nodes = useMemo(() => catalog.data ?? [], [catalog.data]);
  const shown = useMemo(() => visibleNodes(nodes, search, open), [nodes, search, open]);
  const hasChildren = useMemo(() => new Set(nodes.map((n) => n.parentId).filter((p): p is number => p != null)), [nodes]);
  const selected = nodes.find((n) => n.id === selectedId);

  const toggle = (id: number) => {
    const next = new Set(open);
    if (next.has(id)) {
      next.delete(id);
    } else {
      next.add(id);
    }
    setOpen(next);
  };

  return (
    <div className="page wide fa-page">
      <div className="crumb">
        {t('module.FixedAssets')} › {t('fa.menu.classification')} › {t('menu.faCatalog')}
      </div>
      <div className="head">
        <h1>{t('menu.faCatalog')}</h1>
      </div>
      <div className="sub2">{t('fa.catalog.subtitle')}</div>
      {catalog.isError && <LoadError message={catalog.error.message} onRetry={() => void catalog.refetch()} />}
      <div className="split">
        <section className="card list-card" aria-label={t('menu.faCatalog')}>
          <div className="toolbar">
            <input
              className="cell-input"
              type="search"
              value={search}
              placeholder={t('fa.catalog.search')}
              aria-label={t('fa.catalog.search')}
              onChange={(e) => setSearch(e.target.value)}
            />
          </div>
          {catalog.data === undefined && !catalog.isError && (
            <p className="muted" role="status">
              {t('app.loading')}
            </p>
          )}
          {catalog.data !== undefined && shown.length === 0 && <p className="muted">{t('fa.catalog.empty')}</p>}
          <ul className="tree-list" role="tree" aria-label={t('menu.faCatalog')}>
            {shown.map((n) => {
              const parent = hasChildren.has(n.id);
              const expanded = search.trim() !== '' || open.has(n.id);
              return (
                <li
                  key={n.id}
                  role="treeitem"
                  aria-level={n.level}
                  aria-expanded={parent ? expanded : undefined}
                  aria-selected={n.id === selectedId}
                  style={{ paddingInlineStart: `${(n.level - 1) * 1.1}rem` }}
                >
                  {parent ? (
                    <button
                      type="button"
                      className="icon-button"
                      aria-label={t(expanded ? 'fa.catalog.collapse' : 'fa.catalog.expand')}
                      onClick={() => toggle(n.id)}
                    >
                      {expanded ? '▾' : '▸'}
                    </button>
                  ) : (
                    <span className="tree-spacer" aria-hidden="true" />
                  )}
                  <button type="button" className="link-button" aria-current={n.id === selectedId} onClick={() => setSelectedId(n.id)}>
                    <span className="mono">{n.code}</span> {n.name}
                  </button>
                  {n.validTo != null && <span className="pill bad">{t('fa.catalog.abrogated')}</span>}
                </li>
              );
            })}
          </ul>
        </section>
        <section className="card">
          {selected === undefined ? (
            <p className="muted">{t('fa.catalog.pick')}</p>
          ) : (
            <ClassDetail node={selected} groups={(groups.data ?? []).filter((g) => g.classificationCode === selected.code)} />
          )}
        </section>
      </div>
    </div>
  );
}

function ClassDetail({ node, groups }: { readonly node: ClassificationNode; readonly groups: readonly { id: number; code: string; name: string }[] }) {
  const range = lifeRange(node.minLifeYears, node.maxLifeYears);
  return (
    <>
      <h2>
        <span className="mono">{node.code}</span> {node.name}
      </h2>
      <dl className="facts">
        <dt>{t('fa.catalog.life')}</dt>
        <dd>{range ?? '—'}</dd>
        <dt>{t('fa.catalog.category')}</dt>
        <dd>{node.fiscalCategory === 0 ? '—' : t('fa.catalog.categoryN', { n: node.fiscalCategory })}</dd>
        <dt>{t('fa.catalog.selectable')}</dt>
        <dd>{t(node.isSelectable ? 'common.yes' : 'fa.catalog.notSelectable')}</dd>
        {node.validTo != null && (
          <>
            <dt>{t('fa.catalog.validTo')}</dt>
            <dd>{formatDate(new Date(`${node.validTo}T12:00:00`))}</dd>
          </>
        )}
      </dl>
      {node.isSelectable && (
        <>
          <h3 className="sec-h">{t('fa.catalog.taxMethods')}</h3>
          <p>
            {allowedTaxMethods(node.fiscalCategory)
              .map((m) => t(`fa.method.${m}` as TextKey))
              .join(' · ')}
          </p>
          <p className="muted small">{t('fa.catalog.taxMethodsHelp')}</p>
        </>
      )}
      <h3 className="sec-h">{t('fa.catalog.groups')}</h3>
      {groups.length === 0 ? (
        <p className="muted">{t('fa.catalog.noGroups')}</p>
      ) : (
        <ul>
          {groups.map((g) => (
            <li key={g.id}>
              <span className="mono">{g.code}</span> {g.name}
            </li>
          ))}
        </ul>
      )}
    </>
  );
}
