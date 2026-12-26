import { useEffect, useMemo, useRef } from 'react';
import { L10n, loadCldr } from '@syncfusion/ej2-base';
import { DatePickerComponent, type ChangedEventArgs } from '@syncfusion/ej2-react-calendars';
import { t } from '../i18n';
import { unsavedChanges } from './UnsavedChanges';

// Campul de data comun (ST4: DatePicker Syncfusion printr-o componenta proprie). Afiseaza si accepta zz.ll.aaaa (UI-06),
// calendarul e in romana, cu saptamana de luni. Valoarea ramane text, ca in formulare: „aaaa-ll-zz” (format „iso”, ca vechiul
// <input type="date">) sau „zz.ll.aaaa” (format „ro”, ca vechile casete text); data goala sau invalida = „”.

export type DateValueFormat = 'iso' | 'ro';

const LOCALE = 'ro';
let cultureLoaded = false;

/** Datele CLDR „ro” pentru calendar (lunile, zilele), construite din Intl: Syncfusion vine numai cu en-US. */
export function loadRomanianCulture(): void {
  if (cultureLoaded) {
    return;
  }
  cultureLoaded = true;
  const names = (options: Intl.DateTimeFormatOptions, dates: Date[]) =>
    dates.map((d) => new Intl.DateTimeFormat('ro-RO', { ...options, timeZone: 'UTC' }).format(d));
  const months = Array.from({ length: 12 }, (_, i) => new Date(Date.UTC(2026, i, 15)));
  // 4 ianuarie 2026 e duminica: CLDR numeste zilele sun…sat.
  const days = Array.from({ length: 7 }, (_, i) => new Date(Date.UTC(2026, 0, 4 + i)));
  const byIndex = (values: string[]) => Object.fromEntries(values.map((v, i) => [String(i + 1), v]));
  const byDay = (values: string[]) =>
    Object.fromEntries(values.map((v, i): [string, string] => [String(['sun', 'mon', 'tue', 'wed', 'thu', 'fri', 'sat'][i]), v]));
  const monthSet = {
    abbreviated: byIndex(names({ month: 'short' }, months)),
    narrow: byIndex(names({ month: 'narrow' }, months)),
    wide: byIndex(names({ month: 'long' }, months)),
  };
  const shortDays = names({ weekday: 'short' }, days).map((d) => d.replace('.', ''));
  const daySet = {
    abbreviated: byDay(shortDays),
    // Antetul calendarului: doua litere (Lu, Ma, Mi…), cu majuscula.
    short: byDay(shortDays.map((d) => d.charAt(0).toLocaleUpperCase('ro-RO') + d.slice(1, 2))),
    narrow: byDay(names({ weekday: 'narrow' }, days)),
    wide: byDay(names({ weekday: 'long' }, days)),
  };
  loadCldr({
    main: {
      [LOCALE]: {
        identity: { language: LOCALE },
        dates: {
          calendars: {
            gregorian: {
              months: { format: monthSet, 'stand-alone': monthSet },
              days: { format: daySet, 'stand-alone': daySet },
              dayPeriods: { format: { abbreviated: { am: 'a.m.', pm: 'p.m.' }, wide: { am: 'a.m.', pm: 'p.m.' } } },
              eras: { eraNames: { 0: 'înainte de Hristos', 1: 'după Hristos' }, eraAbbr: { 0: 'î.Hr.', 1: 'd.Hr.' }, eraNarrow: { 0: 'î.Hr.', 1: 'd.Hr.' } },
              dateFormats: { full: 'EEEE, d MMMM y', long: 'd MMMM y', medium: 'dd.MM.y', short: 'dd.MM.y' },
              timeFormats: { full: 'HH:mm:ss zzzz', long: 'HH:mm:ss z', medium: 'HH:mm:ss', short: 'HH:mm' },
              dateTimeFormats: {
                full: '{1}, {0}',
                long: '{1}, {0}',
                medium: '{1}, {0}',
                short: '{1}, {0}',
                // Sabloanele cerute de calendar (zi, luna, an, deceniu); unul lipsa opreste randarea vederii respective.
                availableFormats: {
                  d: 'd',
                  E: 'ccc',
                  Ed: 'E d',
                  M: 'L',
                  MMM: 'LLL',
                  MMMd: 'd MMM',
                  MMMMd: 'd MMMM',
                  y: 'y',
                  yM: 'MM.y',
                  yMMM: 'MMM y',
                  yMMMM: 'MMMM y',
                  yMMMd: 'd MMM y',
                  yMd: 'dd.MM.y',
                  GyMMM: 'MMM y G',
                },
              },
            },
          },
          timeZoneNames: { hourFormat: '+HH:mm;-HH:mm', gmtFormat: 'GMT{0}', gmtZeroFormat: 'GMT' },
        },
        numbers: {
          defaultNumberingSystem: 'latn',
          'symbols-numberSystem-latn': {
            decimal: ',',
            group: '.',
            list: ';',
            percentSign: '%',
            plusSign: '+',
            minusSign: '-',
            exponential: 'E',
            nan: 'NaN',
            infinity: '∞',
            timeSeparator: ':',
          },
          'decimalFormats-numberSystem-latn': { standard: '#,##0.###' },
        },
      },
    },
    supplemental: { numberingSystems: { latn: { _digits: '0123456789', _type: 'numeric' } } },
  });
  L10n.load({ [LOCALE]: { datepicker: { placeholder: t('date.placeholder'), today: t('date.today') }, calendar: { today: t('date.today') } } });
}

/** Textul formularului ca Date (miezul noptii, ora locala); null pentru gol sau invalid. */
export function parseDateValue(value: string | null | undefined, format: DateValueFormat): Date | null {
  const text = (value ?? '').trim();
  const match = format === 'iso' ? /^(\d{4})-(\d{2})-(\d{2})$/.exec(text) : /^(\d{1,2})\.(\d{1,2})\.(\d{4})$/.exec(text);
  if (match === null) {
    return null;
  }
  const [year, month, day] = format === 'iso' ? [match[1], match[2], match[3]].map(Number) : [match[3], match[2], match[1]].map(Number);
  const date = new Date(year ?? 0, (month ?? 0) - 1, day ?? 0);
  return date.getFullYear() === year && date.getMonth() === (month ?? 0) - 1 && date.getDate() === day ? date : null;
}

/** Date ca text al formularului; „” pentru null. */
export function formatDateValue(value: Date | null | undefined, format: DateValueFormat): string {
  if (value == null || Number.isNaN(value.getTime())) {
    return '';
  }
  const dd = String(value.getDate()).padStart(2, '0');
  const mm = String(value.getMonth() + 1).padStart(2, '0');
  const yyyy = String(value.getFullYear()).padStart(4, '0');
  return format === 'iso' ? `${yyyy}-${mm}-${dd}` : `${dd}.${mm}.${yyyy}`;
}

export interface DateInputProps {
  readonly value: string | null | undefined;
  readonly onChange: (value: string) => void;
  /** Forma textului din formular; implicit „iso” (aaaa-ll-zz). */
  readonly format?: DateValueFormat;
  readonly id?: string;
  readonly disabled?: boolean;
  /** Fara buton de golire, pentru datele obligatorii (ziua casei, data documentului). */
  readonly required?: boolean;
  readonly invalid?: boolean;
  readonly onBlur?: () => void;
  readonly className?: string;
  readonly 'aria-label'?: string;
  readonly 'aria-labelledby'?: string;
  readonly 'aria-describedby'?: string;
}

/**
 * Selectorul de data al aplicatiei: se scrie zz.ll.aaaa (si z.l.aaaa sau zzllaaaa) sau se alege din calendar. Un text invalid
 * revine la ultima data valida la iesirea din camp (strictMode), ca formularul sa nu salveze in tacere o data goala.
 */
export function DateInput({ value, onChange, format = 'iso', id, disabled, required, invalid, onBlur, className, ...aria }: DateInputProps) {
  loadRomanianCulture();
  const date = useMemo(() => parseDateValue(value, format), [value, format]);
  const picker = useRef<DatePickerComponent>(null);
  const shown = useRef(date);
  useEffect(() => {
    shown.current = date;
  }, [date]);
  /** Filtrul care intreaba de modificarile nesalvate (UI-18): la „Raman” valoarea nu se schimba, deci campul nu s-ar redesena singur. */
  const restoreIfRefused = () => {
    if (!unsavedChanges.isAsking()) {
      return;
    }
    const stop = unsavedChanges.subscribe(() => {
      if (!unsavedChanges.isAsking()) {
        stop();
        // Dupa raspuns, ecranul isi pune intai valoarea noua, daca a acceptat-o.
        setTimeout(() => {
          if (picker.current !== null) {
            picker.current.value = shown.current as Date;
          }
        }, 0);
      }
    });
  };
  const classes = ['erp-date', className, invalid === true ? 'e-error' : undefined].filter(Boolean).join(' ');

  return (
    <DatePickerComponent
      ref={picker}
      {...(id === undefined ? {} : { id })}
      locale={LOCALE}
      format="dd.MM.yyyy"
      inputFormats={['dd.MM.yyyy', 'd.M.yyyy', 'ddMMyyyy', 'dd.MM.yy', 'd.M.yy']}
      placeholder={t('date.placeholder')}
      firstDayOfWeek={1}
      showTodayButton
      showClearButton={required !== true}
      allowEdit
      strictMode
      enabled={disabled !== true}
      value={date ?? (null as unknown as Date)}
      cssClass={classes}
      // Syncfusion pune latimea in style; variabila lasa CSS-ul sa o aleaga (100% implicit, o data in barele de filtre).
      width="var(--date-width, 100%)"
      change={(args: ChangedEventArgs) => {
        const next = formatDateValue(args.value ?? null, format);
        if (next !== (value ?? '')) {
          onChange(next);
          restoreIfRefused();
        }
      }}
      blur={() => onBlur?.()}
      htmlAttributes={{
        ...(aria['aria-label'] === undefined ? {} : { 'aria-label': aria['aria-label'] }),
        ...(aria['aria-labelledby'] === undefined ? {} : { 'aria-labelledby': aria['aria-labelledby'] }),
        ...(aria['aria-describedby'] === undefined ? {} : { 'aria-describedby': aria['aria-describedby'] }),
        'aria-invalid': invalid === true ? 'true' : 'false',
      }}
    />
  );
}
