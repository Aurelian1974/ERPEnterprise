import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

export type UnresolvedAddress = components['schemas']['UnresolvedAddressDto'];

/** Tipul adresei (AddressCityKind): 1-4 ale organizatiei, 5 sediul partenerului, 6 o adresa a partenerului. */
export const PARTNER_SEAT = 5;
export const PARTNER_ADDRESS = 6;

export type AddressArea = 'organization' | 'partners';

export const addressCityKeys = {
  all: ['address-city'] as const,
  list: (area: AddressArea) => ['address-city', area] as const,
};

/** Adresele din Romania fara localitate SIRUTA (N1.8), cu cel mult trei propuneri din judet. */
export function useUnresolvedAddresses(area: AddressArea, enabled: boolean) {
  return useQuery({
    queryKey: addressCityKeys.list(area),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) =>
      unwrap(
        area === 'organization'
          ? await api.GET('/api/core/addresses/unresolved/organization', { signal })
          : await api.GET('/api/core/addresses/unresolved/partners', { signal }),
      ),
  });
}

/** Leaga adresa de localitatea SIRUTA aleasa; serverul pune si numele oficial. */
export async function setAddressCity(address: UnresolvedAddress, citySirutaCode: number): Promise<void> {
  if (address.kind === PARTNER_SEAT || address.kind === PARTNER_ADDRESS) {
    unwrap(
      await api.PUT('/api/core/addresses/partner-city', {
        body: { partnerId: address.ownerId, addressId: address.kind === PARTNER_ADDRESS ? address.id : null, citySirutaCode },
      }),
    );
  } else {
    unwrap(await api.PUT('/api/core/addresses/organization-city', { body: { kind: address.kind, id: address.id, citySirutaCode } }));
  }
}
