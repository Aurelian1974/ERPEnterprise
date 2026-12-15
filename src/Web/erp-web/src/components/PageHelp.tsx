import { useEffect, useId, useState } from 'react';
import { BookOpen, CircleHelp, Info, X } from 'lucide-react';
import { Link } from 'react-router';
import { helpChapter } from '../help/helpChapters';
import { t, type TextKey } from '../i18n';

export type { HelpSection } from '../help/helpChapters';

const storageKey = (id: string) => `erp.help.${id}`;

function readOpen(id: string): boolean {
  try {
    return window.localStorage.getItem(storageKey(id)) === '1';
  } catch {
    return false;
  }
}

function writeOpen(id: string, open: boolean) {
  try {
    window.localStorage.setItem(storageKey(id), open ? '1' : '0');
  } catch {
    // Fara localStorage (navigare privata), panoul doar nu-si mai aminteste starea.
  }
}

/**
 * Starea panoului de ajutor al unui ecran (`id` = capitolul din manual). Se pastreaza in browser, ca utilizatorul care l-a inchis sa nu-l mai vada la fiecare intrare.
 */
export function usePageHelp(id: string) {
  const [open, setOpen] = useState(() => readOpen(id));
  const toggle = (next: boolean) => {
    setOpen(next);
    writeOpen(id, next);
  };
  return { open, toggle };
}

/** Butonul „Ajutor” (cerc cu semnul întrebării + text), aliniat la dreapta antetului ecranului. */
export function HelpButton({
  open,
  onToggle,
  small = false,
}: {
  readonly open: boolean;
  readonly onToggle: (open: boolean) => void;
  readonly small?: boolean;
}) {
  return (
    <button type="button" className={small ? 'help-button small' : 'help-button'} aria-expanded={open} onClick={() => onToggle(!open)}>
      <CircleHelp size={small ? 14 : 16} aria-hidden="true" />
      {t('help.button')}
    </button>
  );
}

/**
 * Panoul de ajutor al ecranului, lateral in dreapta: „Pe scurt”, sectiunile pliabile (prima deschisa), „Vezi și” si legatura spre capitolul din manual.
 * Cat e deschis, continutul paginii lasa loc panoului (clasa `help-open` pe body), ca formularul sa ramana vizibil.
 */
export function HelpPanel({ chapter, onClose }: { readonly chapter: string; readonly onClose: () => void }) {
  const c = helpChapter(chapter);
  useEffect(() => {
    document.body.classList.add('help-open');
    return () => document.body.classList.remove('help-open');
  }, []);
  if (c === undefined) return null;
  const related = (c.seeAlso ?? []).map(helpChapter).filter((r) => r !== undefined);
  return (
    <aside className="help-drawer no-print" aria-label={t(c.title)}>
      <div className="help-head">
        <h2>{t(c.title)}</h2>
        <button type="button" className="icon-btn" aria-label={t('help.close')} title={t('help.close')} onClick={onClose}>
          <X size={16} aria-hidden="true" />
        </button>
      </div>
      <div className="help-body">
        <div className="help-short">
          <strong>{t('help.short')}</strong>
          <p>{t(c.intro)}</p>
        </div>
        {c.sections.map((s, i) => (
          <details key={s.title} open={i === 0}>
            <summary>{t(s.title)}</summary>
            {s.steps === true ? (
              <ol>
                {s.items.map((k) => (
                  <li key={k}>{t(k)}</li>
                ))}
              </ol>
            ) : (
              s.items.map((k) => <p key={k}>{t(k)}</p>)
            )}
          </details>
        ))}
        {related.length > 0 && (
          <div className="help-see-also">
            <strong>{t('help.seeAlso')}</strong>
            <ul>
              {related.map((r) => (
                <li key={r.id}>
                  <Link to={`/ajutor/${r.id}`}>{t(r.title)}</Link>
                </li>
              ))}
            </ul>
          </div>
        )}
      </div>
      <div className="help-foot">
        <Link className="btn ghost" to={`/ajutor/${c.id}`}>
          <BookOpen size={16} aria-hidden="true" />
          {t('help.openManual')}
        </Link>
      </div>
    </aside>
  );
}

/** Butonul de ajutor si panoul unui ecran, legate de capitolul din manual. */
export function PageHelp({ chapter, small = false }: { readonly chapter: string; readonly small?: boolean }) {
  const help = usePageHelp(chapter);
  return (
    <>
      <HelpButton open={help.open} onToggle={help.toggle} small={small} />
      {help.open && <HelpPanel chapter={chapter} onClose={() => help.toggle(false)} />}
    </>
  );
}

/**
 * Explicatia unui camp (ⓘ langa eticheta): apare la trecerea mouse-ului sau la focus din tastatura si dispare la Escape.
 * Butonul nu face parte din numele accesibil al campului: textul explicatiei e legat de buton, nu de camp.
 */
export function FieldHelp({ text }: { readonly text: TextKey }) {
  const [open, setOpen] = useState(false);
  const id = useId();
  return (
    <span className="field-help" onMouseEnter={() => setOpen(true)} onMouseLeave={() => setOpen(false)}>
      <button
        type="button"
        className="field-help-btn"
        aria-label={t('help.field')}
        aria-describedby={open ? id : undefined}
        aria-expanded={open}
        onFocus={() => setOpen(true)}
        onBlur={() => setOpen(false)}
        onKeyDown={(e) => {
          if (e.key === 'Escape') setOpen(false);
        }}
        onClick={(e) => {
          e.preventDefault();
          setOpen(!open);
        }}
      >
        <Info size={14} aria-hidden="true" />
      </button>
      {open && (
        <span role="tooltip" id={id} className="field-help-tip">
          {t(text)}
        </span>
      )}
    </span>
  );
}
