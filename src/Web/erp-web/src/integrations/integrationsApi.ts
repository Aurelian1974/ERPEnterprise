import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

export type AnafConnection = components['schemas']['AnafConnectionDto'];
export type SaveAnafConnection = components['schemas']['SaveAnafConnection'];
export type AnafServedCompany = components['schemas']['AnafServedCompanyDto'];
export type SaveAnafCompany = components['schemas']['SaveAnafCompany'];
export type IntegrationSettings = components['schemas']['IntegrationSettingsDto'];
export type SaveIntegrationSettings = components['schemas']['SaveIntegrationSettings'];

export const integrationsKeys = {
  connections: ['integrations', 'anaf', 'connections'] as const,
  companies: ['integrations', 'anaf', 'companies'] as const,
  settings: ['integrations', 'anaf', 'settings'] as const,
};

/** Starea conexiunii ANAF (02.14, 3.1): 1 neautorizată, 2 activă, 3 expiră curând, 4 expirată, 5 dezactivată. */
export const AnafStatus = { Unauthorized: 1, Active: 2, ExpiringSoon: 3, Expired: 4, Disabled: 5 } as const;

/** Navigarea browserului spre ANAF (4.1 pasul 2) și adresa instalării; separate ca testele să le poată urmări. */
export const browser = {
  origin: (): string => window.location.origin,
  go: (url: string): void => window.location.assign(url),
};

/** Adresa de callback a acestei instalări, de declarat exact așa la înregistrarea aplicației în portalul ANAF (4.1 pasul 1). */
export function callbackUrl(origin: string = browser.origin()): string {
  return `${origin}/api/integrations/anaf/callback`;
}

export function useAnafConnections() {
  return useQuery({
    queryKey: integrationsKeys.connections,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/integrations/anaf/connections', { signal })),
  });
}

export function useAnafCompanies() {
  return useQuery({
    queryKey: integrationsKeys.companies,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/integrations/anaf/companies', { signal })),
  });
}

export function useIntegrationSettings() {
  return useQuery({
    queryKey: integrationsKeys.settings,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/integrations/anaf/settings', { signal })),
  });
}

export async function saveAnafConnection(body: SaveAnafConnection) {
  return body.id === null
    ? unwrap(await api.POST('/api/integrations/anaf/connections', { body }))
    : unwrap(await api.PUT('/api/integrations/anaf/connections/{id}', { params: { path: { id: body.id } }, body }));
}

export async function setAnafConnectionEnabled(id: number, enabled: boolean) {
  return unwrap(await api.PUT('/api/integrations/anaf/connections/{id}/enabled', { params: { path: { id } }, body: { id, enabled } }));
}

/** Adresa ANAF la care se trimite browserul pentru alegerea certificatului (4.1 pasul 2). */
export async function startAnafAuthorization(id: number) {
  return unwrap(await api.GET('/api/integrations/anaf/connections/{id}/authorize', { params: { path: { id } } }));
}

export async function saveAnafCompany(body: SaveAnafCompany) {
  return unwrap(await api.PUT('/api/integrations/anaf/companies/current', { body }));
}

export async function saveIntegrationSettings(body: SaveIntegrationSettings) {
  return unwrap(await api.PUT('/api/integrations/anaf/settings', { body }));
}
