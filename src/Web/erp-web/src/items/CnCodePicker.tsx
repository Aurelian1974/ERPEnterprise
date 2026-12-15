import { useMemo } from 'react';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import { t } from '../i18n';
import { SearchPicker, type PickItem } from '../inventory/LotPickers';
import { cnText } from '../purchasing/importApi';

/** Codurile NC8 in vigoare care incep cu cifrele tastate (spatiile ignorate) sau a caror descriere contine textul. */
async function findCnCodes(text: string): Promise<PickItem[]> {
  if (text === '') {
    return [];
  }
  const rows = unwrap(await api.GET('/api/core/cn-codes', { params: { query: { Query: text, OnlyNc8: true, Top: 50 } } }));
  return rows.flatMap((r) => (r.code === null || r.code === undefined ? [] : [{ value: r.code, text: `${cnText(r.code)} · ${r.nameRo}` }]));
}

/** Alegerea codului NC8 din nomenclatorul in vigoare (02.04 A6 3.6): cautare dupa cod sau denumire; golirea lasa campul fara cod. */
export function CnCodePicker({
  value,
  onChange,
  width = '100%',
  disabled = false,
}: {
  readonly value: string | null;
  readonly onChange: (code: string | null) => void;
  readonly width?: string;
  readonly disabled?: boolean;
}) {
  const selected = useMemo(() => (value === null || value === '' ? undefined : { id: value, label: cnText(value) }), [value]);
  return (
    <SearchPicker
      selected={selected}
      find={findCnCodes}
      placeholder={t('item.cn.search')}
      className="cn-picker"
      width={width}
      popupWidth="520px"
      disabled={disabled}
      onPick={(item) => onChange(item === undefined ? null : item.value)}
    />
  );
}
