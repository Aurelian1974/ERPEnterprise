import { useRef, useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { useCurrentUser } from '../api/session';
import { problemMessage } from '../api/problem';
import { LoadError } from '../components/LoadError';
import { useNotifier } from '../components/Notifier';
import { t } from '../i18n';
import { addressCityKeys, setAddressCity, useUnresolvedAddresses, type AddressArea, type UnresolvedAddress } from './addressCityApi';
import { cityLabel, searchCities } from './cityApi';

/**
 * N1.8: adresele din Romania ramase fara localitate SIRUTA dupa completarea automata (numele nu era unic sau nu exista in judet).
 * Pentru fiecare se alege pe loc o propunere din judet sau alta localitate cautata; adresa dispare din lista dupa alegere.
 */
export function AddressCityPage() {
  const user = useCurrentUser().data;
  const canOrg = user?.permissions.includes('Core.Company.Manage') ?? false;
  const canPartners = user?.permissions.includes('Core.Partner.Manage') ?? false;
  return (
    <div className="page wide">
      <div className="crumb">
        {t('menu.config')} › {t('menu.addressCity')}
      </div>
      <div className="head">
        <h1>{t('menu.addressCity')}</h1>
      </div>
      <p className="muted">{t('addressCity.intro')}</p>
      {canOrg && <AddressSection area="organization" title={t('addressCity.organization')} />}
      {canPartners && <AddressSection area="partners" title={t('addressCity.partners')} />}
    </div>
  );
}

function AddressSection({ area, title }: { readonly area: AddressArea; readonly title: string }) {
  const list = useUnresolvedAddresses(area, true);
  return (
    <section className="card">
      <h2>{title}</h2>
      {list.isError && <LoadError message={problemMessage(list.error)} onRetry={() => void list.refetch()} />}
      <table className="simple compact">
        <thead>
          <tr>
            <th scope="col">{t('addressCity.owner')}</th>
            <th scope="col">{t('addressCity.address')}</th>
            <th scope="col">{t('addressCity.county')}</th>
            <th scope="col">{t('addressCity.city')}</th>
            <th scope="col">{t('addressCity.choose')}</th>
          </tr>
        </thead>
        <tbody>
          {(list.data ?? []).map((a) => (
            <tr key={`${a.kind}-${a.id}`}>
              <td>
                {a.ownerCode === null || a.ownerCode === undefined ? '' : `${a.ownerCode} `}
                {a.ownerName}
                {a.label === null || a.label === undefined ? '' : ` · ${a.label}`}
              </td>
              <td>{a.address ?? ''}</td>
              <td>{a.countyCode ?? ''}</td>
              <td>{a.city ?? ''}</td>
              <td>
                <CityChooser address={a} />
              </td>
            </tr>
          ))}
          {list.data?.length === 0 && (
            <tr>
              <td colSpan={5} className="muted">
                {t('addressCity.empty')}
              </td>
            </tr>
          )}
        </tbody>
      </table>
    </section>
  );
}

function CityChooser({ address }: { readonly address: UnresolvedAddress }) {
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [search, setSearch] = useState('');
  const [busy, setBusy] = useState(false);
  // Un dublu clic nu trimite cererea de doua ori: starea „ocupat” se aplica abia la urmatoarea randare.
  const running = useRef(false);
  const county = address.countyCode ?? '';
  const term = search.trim();
  const found = useQuery({
    queryKey: ['address-city', 'search', county, term],
    enabled: county !== '' && term.length >= 2,
    placeholderData: keepPreviousData,
    queryFn: () => searchCities(county, term),
  });

  const choose = async (sirutaCode: number) => {
    if (running.current) {
      return;
    }
    running.current = true;
    setBusy(true);
    try {
      await setAddressCity(address, sirutaCode);
      notify(t('addressCity.saved'));
      await queryClient.invalidateQueries({ queryKey: addressCityKeys.all });
    } catch (error) {
      notify(problemMessage(error), 'error');
    } finally {
      running.current = false;
      setBusy(false);
    }
  };

  return (
    <div className="actions">
      {address.proposals.map((p) => (
        <button key={p.sirutaCode} type="button" className="btn" disabled={busy} onClick={() => void choose(p.sirutaCode)}>
          {p.name}
        </button>
      ))}
      <input
        aria-label={t('addressCity.search')}
        placeholder={t('addressCity.search')}
        value={search}
        disabled={busy || county === ''}
        onChange={(e) => setSearch(e.target.value)}
      />
      {term.length >= 2 &&
        (found.data ?? []).slice(0, 10).map((c) => (
          <button key={c.sirutaCode} type="button" className="btn link" disabled={busy} onClick={() => void choose(c.sirutaCode)}>
            {cityLabel(c)}
          </button>
        ))}
    </div>
  );
}
