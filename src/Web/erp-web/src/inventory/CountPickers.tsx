import { useState } from 'react';
import { X } from 'lucide-react';
import { api } from '../api/client';
import { errorMessage, unwrap } from '../api/problem';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { countStatusLabel, useCounts } from './countsApi';

/** Alegerea unui inventar (numar, gestiune, stare), comuna listelor, diferentelor si finalizarii; minStatus ascunde inventarele mai putin avansate. */
export function CountSelect({
  value,
  onChange,
  minStatus = 1,
}: {
  readonly value: number | undefined;
  readonly onChange: (id: number | undefined) => void;
  readonly minStatus?: number;
}) {
  const counts = useCounts(undefined, false);
  const rows = (counts.data ?? []).filter((c) => c.status >= minStatus && c.status !== 6);
  return (
    <select
      className="chip"
      aria-label={t('inv.count.choose')}
      value={value ?? ''}
      onChange={(e) => onChange(e.target.value === '' ? undefined : Number(e.target.value))}
    >
      <option value="">{t('inv.count.choose')}</option>
      {rows.map((c) => (
        <option key={c.id} value={c.id}>{`${c.number} · ${c.warehouseCode} · ${t(countStatusLabel(c.status))}`}</option>
      ))}
    </select>
  );
}

/** Alegerea unui angajat al firmei dupa nume (comisia, imputarile). */
export function EmployeePicker({
  value,
  onChange,
  placeholder,
  search: searchFn,
}: {
  readonly value: { id: number; name: string } | undefined;
  readonly onChange: (e: { id: number; name: string } | undefined) => void;
  readonly placeholder: string;
  /** Cautarea proprie a modulului (de exemplu primitorii bonului prin Stocuri); implicit lista angajatilor din Nucleu. */
  readonly search?: (text: string) => Promise<{ id: number; name: string }[]>;
}) {
  const [search, setSearch] = useState('');
  const [options, setOptions] = useState<{ id: number; name: string }[]>([]);
  const { notify } = useNotifier();
  if (value !== undefined) {
    return (
      <button type="button" className="chip on" onClick={() => onChange(undefined)}>
        {value.name} <X size={14} aria-hidden="true" />
      </button>
    );
  }
  const find = async () => {
    try {
      if (searchFn !== undefined) {
        setOptions(await searchFn(search.trim()));
        return;
      }
      const page = unwrap(await api.GET('/api/core/employees', { params: { query: { Search: search.trim(), IsActive: true, Page: 1, PageSize: 10 } } }));
      setOptions(page.items.map((e) => ({ id: e.id, name: `${e.firstName} ${e.lastName}` })));
    } catch (e) {
      setOptions([]);
      notify(errorMessage(e, t('app.loadError')), 'error');
    }
  };
  return (
    <span className="picker">
      <input
        className="cell-input"
        placeholder={placeholder}
        aria-label={placeholder}
        value={search}
        onChange={(e) => setSearch(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Enter') {
            void find();
          }
        }}
      />
      <button type="button" className="btn ghost" onClick={() => void find()}>
        {t('inv.doc.find')}
      </button>
      {options.map((o) => (
        <button
          key={o.id}
          type="button"
          className="chip"
          onClick={() => {
            onChange(o);
            setOptions([]);
          }}
        >
          {o.name}
        </button>
      ))}
    </span>
  );
}
