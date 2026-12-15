import { useMemo, useState } from 'react';
import { ArrowRight, ExternalLink, Printer, Search } from 'lucide-react';
import { Link, useOutletContext, useParams } from 'react-router';
import type { CurrentUser } from '../api/session';
import { t, type TextKey } from '../i18n';
import { helpChapters, type HelpChapter } from './helpChapters';

/** Comparare fara majuscule si diacritice („livrare” gaseste „Livrare”, „pret” gaseste „preț”). */
const fold = (s: string) =>
  s
    .normalize('NFD')
    .replace(/\p{Diacritic}/gu, '')
    .toLowerCase();

function chapterText(c: HelpChapter): string {
  const keys: TextKey[] = [c.title, c.intro, ...(c.flow ?? []), ...c.sections.flatMap((s) => [s.title, ...s.items]), ...(c.errors ?? []).map((e) => e.text)];
  return fold([...keys.map((k) => t(k)), ...(c.errors ?? []).map((e) => e.code)].join(' '));
}

/** Capitolele vizibile: cele ale modulelor licentiate ale utilizatorului (UI-07). */
function visibleChapters(user: CurrentUser | undefined): readonly HelpChapter[] {
  return helpChapters.filter((c) => c.module === undefined || (user?.modules.includes(c.module) ?? false));
}

/**
 * Manualul aplicatiei (/ajutor, /ajutor/:capitol): cautare in toate textele, cuprinsul pe module, capitolul cu „Pe scurt”, fluxul, pasii, erorile frecvente
 * si legatura spre ecran; capitolul se tipareste (numai continutul, fara meniu).
 */
export function HelpCenterPage() {
  const user = useOutletContext<CurrentUser | undefined>();
  const { chapter: chapterId } = useParams();
  const [query, setQuery] = useState('');
  const chapters = visibleChapters(user);
  const texts = useMemo(() => new Map(chapters.map((c) => [c.id, chapterText(c)])), [chapters]);
  const words = fold(query)
    .split(/\s+/)
    .filter((w) => w !== '');
  const found = words.length === 0 ? chapters : chapters.filter((c) => words.every((w) => texts.get(c.id)?.includes(w) ?? false));
  const current = chapterId === undefined ? chapters[0] : chapters.find((c) => c.id === chapterId);
  const groups = [...new Set(found.map((c) => c.group))];

  return (
    <div className="page wide help-center">
      <div className="head no-print">
        <div>
          <h1>{t('help.center.title')}</h1>
          <div className="sub2">{t('help.center.subtitle')}</div>
        </div>
      </div>
      <div className="help-center-body">
        <nav className="card help-toc no-print" aria-label={t('help.center.toc')}>
          <label className="help-search">
            <span className="sr-only">{t('help.center.search')}</span>
            <Search size={16} aria-hidden="true" />
            <input
              type="search"
              className="search"
              value={query}
              placeholder={t('help.center.searchPlaceholder')}
              aria-label={t('help.center.search')}
              onChange={(e) => setQuery(e.target.value)}
            />
          </label>
          {words.length > 0 && (
            <p className="muted small" role="status">
              {found.length === 0 ? t('help.center.none') : t('help.center.matches', { count: found.length })}
            </p>
          )}
          {groups.map((g) => (
            <div key={g} className="help-toc-group">
              <div className="sec">{t(g)}</div>
              <ul>
                {found
                  .filter((c) => c.group === g)
                  .map((c) => (
                    <li key={c.id}>
                      <Link to={`/ajutor/${c.id}`} aria-current={c.id === current?.id ? 'page' : undefined}>
                        {t(c.title)}
                      </Link>
                    </li>
                  ))}
              </ul>
            </div>
          ))}
        </nav>
        {current === undefined ? (
          <section className="card">
            <p className="muted">{t('help.center.notFound')}</p>
          </section>
        ) : (
          <ChapterView chapter={current} />
        )}
      </div>
    </div>
  );
}

function ChapterView({ chapter: c }: { readonly chapter: HelpChapter }) {
  return (
    <article className="card help-chapter print-sheet" aria-labelledby="help-chapter-title">
      <div className="help-chapter-head">
        <h2 id="help-chapter-title">{t(c.title)}</h2>
        <span className="actions no-print">
          {c.screen !== undefined && (
            <Link className="btn ghost" to={c.screen.path}>
              <ExternalLink size={16} aria-hidden="true" />
              {t('help.center.openScreen')}
            </Link>
          )}
          <button type="button" className="btn ghost" onClick={() => window.print()}>
            <Printer size={16} aria-hidden="true" />
            {t('help.center.print')}
          </button>
        </span>
      </div>
      <div className="help-short">
        <strong>{t('help.short')}</strong>
        <p>{t(c.intro)}</p>
      </div>
      {c.flow !== undefined && (
        <section aria-labelledby="help-flow">
          <h3 id="help-flow">{t('help.center.flow')}</h3>
          <ol className="help-flow">
            {c.flow.map((k, i) => (
              <li key={k}>
                <span className="help-flow-step">{t(k)}</span>
                {i < (c.flow?.length ?? 0) - 1 && <ArrowRight size={16} aria-hidden="true" />}
              </li>
            ))}
          </ol>
        </section>
      )}
      {c.sections.map((s) => (
        <section key={s.title}>
          <h3>{t(s.title)}</h3>
          {s.steps === true ? (
            <ol>
              {s.items.map((k) => (
                <li key={k}>{t(k)}</li>
              ))}
            </ol>
          ) : (
            s.items.map((k) => <p key={k}>{t(k)}</p>)
          )}
        </section>
      ))}
      {c.errors !== undefined && c.errors.length > 0 && (
        <section aria-labelledby="help-errors">
          <h3 id="help-errors">{t('help.center.errors')}</h3>
          <table className="help-errors">
            <thead>
              <tr>
                <th scope="col">{t('help.center.errCode')}</th>
                <th scope="col">{t('help.center.errWhat')}</th>
              </tr>
            </thead>
            <tbody>
              {c.errors.map((e) => (
                <tr key={e.code}>
                  <td className="mono">{e.code}</td>
                  <td>{t(e.text)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      )}
      {(c.seeAlso ?? []).length > 0 && (
        <section className="help-see-also no-print">
          <h3>{t('help.seeAlso')}</h3>
          <ul>
            {(c.seeAlso ?? [])
              .map((id) => helpChapters.find((r) => r.id === id))
              .filter((r) => r !== undefined)
              .map((r) => (
                <li key={r.id}>
                  <Link to={`/ajutor/${r.id}`}>{t(r.title)}</Link>
                </li>
              ))}
          </ul>
        </section>
      )}
    </article>
  );
}
