import { useState } from 'react';
import { useOutletContext } from 'react-router';
import type { CurrentUser } from '../api/session';
import { contextName, contextOwner, useContextNode } from '../app/node';
import { tabKeyTarget } from '../components/tabs';
import type { DiscardScope } from '../components/UnsavedChanges';
import { t, type TextKey } from '../i18n';
import { ITEM_SECTIONS, ItemForm, type ItemPrefill, type ItemSection } from './ItemForm';
import type { ItemLookups } from './itemApi';

const sectionLabel: Record<ItemSection, TextKey> = { general: 'item.tab.general', uom: 'item.tab.uom', properties: 'item.tab.properties' };

/** Fișa articolului nou (macheta 05/05b), din Articole sau din linia e-Facturii (R314), cu ce se știe deja despre el în `prefill`. */
export function NewItemPanel({
  lookups,
  canManage,
  prefill,
  guardScope,
  onSaved,
  onCancel,
}: {
  readonly lookups: ItemLookups;
  readonly canManage: boolean;
  readonly prefill?: ItemPrefill;
  readonly guardScope?: DiscardScope;
  readonly onSaved: (id: number) => void;
  readonly onCancel: () => void;
}) {
  const [section, setSection] = useState<ItemSection>('general');
  const user = useOutletContext<CurrentUser>();
  const context = useContextNode(user);
  const newOwner = { key: contextOwner(context), name: contextName(user, context) };
  return (
    <div className="company-panel">
      <div className="tabs" role="tablist" aria-label={t('item.newTitle')}>
        {ITEM_SECTIONS.map((key, index) => (
          <button
            key={key}
            type="button"
            role="tab"
            id={`tab-${key}`}
            aria-selected={section === key}
            aria-controls="item-form"
            tabIndex={section === key ? 0 : -1}
            className={section === key ? 'tab on' : 'tab'}
            onClick={() => setSection(key)}
            onKeyDown={(event) => {
              const target = tabKeyTarget(index, event.key, ITEM_SECTIONS.length);
              if (target !== undefined) {
                event.preventDefault();
                setSection(ITEM_SECTIONS[target] ?? 'general');
              }
            }}
          >
            {t(sectionLabel[key])}
          </button>
        ))}
      </div>
      <div id="item-form" role="tabpanel" aria-labelledby={`tab-${section}`}>
        <ItemForm
          key="new"
          item={undefined}
          lookups={lookups}
          section={section}
          onSection={setSection}
          canManage={canManage}
          onSaved={(saved) => onSaved(saved.id)}
          onCancel={onCancel}
          newOwner={newOwner}
          prefill={prefill}
          guardScope={guardScope}
        />
      </div>
      <p className="muted small">{t('item.saveFirst')}</p>
    </div>
  );
}
