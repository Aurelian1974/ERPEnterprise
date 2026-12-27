import { createContext, useContext, useMemo, type ReactNode } from 'react';
import { Controller, get, type Control, type FieldPath, type FieldValues } from 'react-hook-form';
import { NumericTextBoxComponent, TextBoxComponent } from '@syncfusion/ej2-react-inputs';
import { DropDownListComponent, MultiSelectComponent } from '@syncfusion/ej2-react-dropdowns';
import { SwitchComponent } from '@syncfusion/ej2-react-buttons';
import { t } from '../i18n';
import { DateInput, type DateValueFormat } from './DateInput';
import { choiceLike, emptyLike } from './forms';

// Campurile comune ale formularelor ERP (ST4: componente Syncfusion folosite prin componente proprii): eticheta,
// mesajul de eroare legat prin aria-describedby, starea dezactivata. Valorile sunt cele ale formularului (React Hook Form).

export interface Option {
  readonly value: string;
  readonly text: string;
}

interface FieldProps<T extends FieldValues> {
  readonly control: Control<T>;
  readonly name: FieldPath<T>;
  readonly label: string;
  readonly disabled?: boolean;
  readonly className?: string;
}

function Shell({
  id,
  label,
  error,
  className,
  children,
}: {
  id: string;
  label: string;
  error?: string | undefined;
  className?: string | undefined;
  children: ReactNode;
}) {
  return (
    <div className={className === undefined ? 'field' : `field ${className}`}>
      <label htmlFor={id} id={`${id}-label`}>
        {label}
      </label>
      {children}
      {error !== undefined && (
        <span className="field-error" id={`${id}-error`} role="alert">
          {error}
        </span>
      )}
    </div>
  );
}

/**
 * Prefixul id-urilor campurilor. Doua formulare montate deodata (fisa firmei, pastrata montata intre tab-uri, si
 * contul bancar) au campuri cu acelasi nume (isActive): fara prefix diferit, id-urile s-ar repeta, iar eticheta si
 * listele Syncfusion (construite din id) ar ajunge la campul gresit. Implicit „f”.
 */
export const FieldIdPrefix = createContext('f');

function useFieldId(name: string): string {
  const prefix = useContext(FieldIdPrefix);
  return `${prefix}-${name.replace(/[^A-Za-z0-9]/g, '-')}`;
}

export function TextField<T extends FieldValues>({
  control,
  name,
  label,
  disabled,
  className,
  upper,
  hint,
  password,
  autoComplete,
  numeric,
}: FieldProps<T> & {
  readonly upper?: boolean;
  readonly hint?: ReactNode;
  readonly password?: boolean;
  readonly autoComplete?: string;
  /** Sumă, cantitate, procent: câmpul intră la numerele pe care ecranul le verifică la ieșire și la salvare (`ambiguousFields`). */
  readonly numeric?: boolean;
}) {
  const id = useFieldId(name);
  return (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState, formState }) => (
        <Shell id={id} label={label} error={fieldState.error?.message} className={className}>
          <div className="field-row">
            <TextBoxComponent
              id={id}
              type={password === true ? 'password' : 'text'}
              value={field.value ?? ''}
              input={(args: { value: string }) =>
                field.onChange(emptyLike(upper === true ? args.value.toUpperCase() : args.value, get(formState.defaultValues, name)))
              }
              blur={field.onBlur}
              enabled={disabled !== true}
              cssClass={fieldState.error === undefined ? '' : 'e-error'}
              htmlAttributes={{
                // Syncfusion pune aria-label="textbox"; eticheta vizibila are prioritate prin aria-labelledby.
                'aria-labelledby': `${id}-label`,
                ...(autoComplete === undefined ? {} : { autocomplete: autoComplete }),
                ...(numeric === true ? { inputmode: 'decimal' } : {}),
                'aria-invalid': fieldState.error === undefined ? 'false' : 'true',
                ...(fieldState.error === undefined ? {} : { 'aria-describedby': `${id}-error` }),
              }}
            />
            {hint}
          </div>
        </Shell>
      )}
    />
  );
}

/** Data din formular (DateInput): textul ramane „zz.ll.aaaa”, ca in schemele Zod ale formularelor. */
export function DateField<T extends FieldValues>({
  control,
  name,
  label,
  disabled,
  className,
  required,
  format = 'ro',
}: FieldProps<T> & {
  readonly required?: boolean;
  readonly format?: DateValueFormat;
}) {
  const id = useFieldId(name);
  return (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState, formState }) => (
        <Shell id={id} label={label} error={fieldState.error?.message} className={className}>
          <DateInput
            id={id}
            format={format}
            value={field.value}
            onChange={(text) => field.onChange(emptyLike(text, get(formState.defaultValues, name)))}
            onBlur={field.onBlur}
            {...(disabled === undefined ? {} : { disabled })}
            {...(required === undefined ? {} : { required })}
            invalid={fieldState.error !== undefined}
            aria-labelledby={`${id}-label`}
            {...(fieldState.error === undefined ? {} : { 'aria-describedby': `${id}-error` })}
          />
        </Shell>
      )}
    />
  );
}

export function NumberField<T extends FieldValues>({
  control,
  name,
  label,
  disabled,
  className,
  min,
  max,
  grouping = true,
}: FieldProps<T> & {
  readonly min?: number;
  readonly max?: number;
  /** Separatorul de mii; fara el pentru ani si coduri numerice. */
  readonly grouping?: boolean;
}) {
  const id = useFieldId(name);
  return (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState }) => (
        <Shell id={id} label={label} error={fieldState.error?.message} className={className}>
          <NumericTextBoxComponent
            id={id}
            value={field.value}
            format={grouping ? 'n0' : '0'}
            decimals={0}
            validateDecimalOnType
            showSpinButton={false}
            {...(min === undefined ? {} : { min })}
            {...(max === undefined ? {} : { max })}
            change={(args: { value: number | null }) => field.onChange(args.value ?? 0)}
            enabled={disabled !== true}
            cssClass={fieldState.error === undefined ? '' : 'e-error'}
            htmlAttributes={{ 'aria-labelledby': `${id}-label` }}
          />
        </Shell>
      )}
    />
  );
}

export function SelectField<T extends FieldValues>({
  control,
  name,
  label,
  disabled,
  className,
  options,
  allowEmpty,
  numeric,
}: FieldProps<T> & {
  readonly options: readonly Option[];
  readonly allowEmpty?: string;
  readonly numeric?: boolean;
}) {
  const id = useFieldId(name);
  // Lista stabila intre randari (aceeasi referinta cat timp continutul nu se schimba): o lista noua face DropDownList sa
  // se relege si sa piarda valoarea aleasa in aceeasi randare.
  const key = JSON.stringify([allowEmpty, options]);
  const data = useMemo(() => {
    const [empty, list] = JSON.parse(key) as [string | null, Option[]];
    return empty === null ? list : [{ value: '', text: empty }, ...list];
  }, [key]);
  return (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState }) => (
        <Shell id={id} label={label} error={fieldState.error?.message} className={className}>
          <DropDownListComponent
            id={id}
            dataSource={data as unknown as { [key: string]: object }[]}
            fields={{ text: 'text', value: 'value' }}
            value={field.value === null || field.value === undefined ? '' : String(field.value)}
            placeholder={t('common.select')}
            allowFiltering={data.length > 10}
            select={(args: { itemData: { value?: string | null } | null }) => {
              // „select” vine doar din alegerea utilizatorului (mouse sau tastatura); „change” apare si la relegarea listei.
              const raw = args.itemData?.value;
              const value = raw === undefined || raw === null || raw === '' ? null : raw;
              field.onChange(numeric === true && value !== null ? Number(value) : value);
            }}
            enabled={disabled !== true}
            cssClass={fieldState.error === undefined ? '' : 'e-error'}
            htmlAttributes={{ 'aria-label': label }}
          />
        </Shell>
      )}
    />
  );
}

/** Alegere multipla dintr-o lista (de exemplu zilele de livrare); valoarea formularului e lista de valori alese. */
export function MultiSelectField<T extends FieldValues>({
  control,
  name,
  label,
  disabled,
  className,
  options,
}: FieldProps<T> & {
  readonly options: readonly Option[];
}) {
  const id = useFieldId(name);
  const key = JSON.stringify(options);
  const data = useMemo(() => JSON.parse(key) as Option[], [key]);
  return (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState, formState }) => (
        <Shell id={id} label={label} error={fieldState.error?.message} className={className}>
          <MultiSelectComponent
            id={id}
            dataSource={data as unknown as { [key: string]: object }[]}
            fields={{ text: 'text', value: 'value' }}
            value={field.value ?? []}
            mode="Box"
            placeholder={t('common.select')}
            change={(args: { value: unknown }) =>
              field.onChange(choiceLike(Array.isArray(args.value) ? args.value.map(String) : [], get(formState.defaultValues, name)))
            }
            enabled={disabled !== true}
            cssClass={fieldState.error === undefined ? '' : 'e-error'}
            htmlAttributes={{ 'aria-label': label }}
          />
        </Shell>
      )}
    />
  );
}

export function SwitchField<T extends FieldValues>({ control, name, label, disabled, className, onText }: FieldProps<T> & { readonly onText?: string }) {
  const id = useFieldId(name);
  return (
    <Controller
      control={control}
      name={name}
      render={({ field }) => (
        <Shell id={id} label={label} className={className}>
          <div className="switch-row">
            <SwitchComponent
              id={id}
              checked={field.value === true}
              change={(args: { checked: boolean }) => field.onChange(args.checked)}
              disabled={disabled === true}
              htmlAttributes={{ 'aria-label': label }}
            />
            <span aria-hidden="true">{field.value === true ? (onText ?? t('common.yes')) : t('common.no')}</span>
          </div>
        </Shell>
      )}
    />
  );
}

/** Mesajul unei erori de salvare sau incarcare (ProblemDetails.detail). */
export function ErrorBanner({ message }: { readonly message: string | undefined }) {
  return message === undefined ? null : (
    <div className="banner error" role="alert">
      {message}
    </div>
  );
}
