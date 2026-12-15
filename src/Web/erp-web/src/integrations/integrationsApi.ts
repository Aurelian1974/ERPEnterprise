import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { downloadFile, saveBlob } from '../api/download';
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
  messages: ['integrations', 'anaf', 'messages'] as const,
  requests: ['integrations', 'anaf', 'requests'] as const,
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

// ---------- i2-01 Mesaje SPV ----------

export type AnafMessage = components['schemas']['AnafMessageDto'];
export type AnafRequestRow = components['schemas']['AnafRequestRowDto'];
export type AnafInboxSyncResult = components['schemas']['AnafInboxSyncResult'];

/** Felul mesajului SPV (02.14, 3.1): T factură trimisă, E erori, P factură primită, R mesaj cumpărător. */
export const MESSAGE_KINDS = ['P', 'R', 'T', 'E'] as const;
export type MessageKind = (typeof MESSAGE_KINDS)[number];

/** Starea mesajului: 1 listat, 2 descărcat, 3 predat, 4 eroare la descărcare. */
export const MESSAGE_STATUSES = [1, 2, 3, 4] as const;

/** Starea cererii: 1 în coadă, 2 încărcată, 3 prelucrată, 4 respinsă, 5 eroare de transmitere, 6 abandonată. */
export const REQUEST_STATUSES = [1, 2, 3, 4, 5, 6] as const;
export const RequestStatus = { Queued: 1, Uploaded: 2, Processed: 3, Rejected: 4, TransmissionError: 5, Abandoned: 6 } as const;

export interface MessageFilter {
  readonly from?: string;
  readonly to?: string;
  readonly kind?: MessageKind;
  readonly status?: number;
}

/** Ziua de sfârșit inclusă: intervalul trimis serverului se termină la începutul zilei următoare. */
function untilQuery(to: string | undefined) {
  if (to === undefined) return {};
  const d = new Date(`${to}T00:00:00Z`);
  d.setUTCDate(d.getUTCDate() + 1);
  return { to: d.toISOString() };
}

function rangeQuery(filter: { readonly from?: string; readonly to?: string }) {
  return { ...(filter.from === undefined ? {} : { from: `${filter.from}T00:00:00Z` }), ...untilQuery(filter.to) };
}

export function useAnafMessages(filter: MessageFilter) {
  return useQuery({
    queryKey: [...integrationsKeys.messages, filter],
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/integrations/anaf/messages', {
          params: {
            query: {
              ...rangeQuery(filter),
              ...(filter.kind === undefined ? {} : { kind: filter.kind }),
              ...(filter.status === undefined ? {} : { status: filter.status }),
            },
          },
          signal,
        }),
      ),
    placeholderData: keepPreviousData,
  });
}

export function useAnafRequests(filter: { readonly from?: string; readonly to?: string; readonly status?: number }) {
  return useQuery({
    queryKey: [...integrationsKeys.requests, filter],
    queryFn: async ({ signal }) =>
      unwrap(
        await api.GET('/api/integrations/anaf/requests', {
          params: { query: { ...rangeQuery(filter), ...(filter.status === undefined ? {} : { status: filter.status as AnafRequestRow['status'] }) } },
          signal,
        }),
      ),
    placeholderData: keepPreviousData,
  });
}

export async function retryAnafRequest(id: number) {
  return unwrap(await api.POST('/api/integrations/anaf/requests/{id}/retry', { params: { path: { id } } }));
}

export async function syncAnafInbox() {
  return unwrap(await api.POST('/api/integrations/anaf/inbox/sync', {}));
}

/** ZIP-ul mesajului (factura cu semnătura MF sau erorile), cu numele dat de server. */
export function downloadMessageZip(message: Pick<AnafMessage, 'id' | 'anafId'>) {
  return downloadFile(`/api/integrations/anaf/messages/${message.id}/zip`, {}, `${message.anafId}.zip`);
}

// ---------- i4-01 Validare XML ----------

export type EInvoiceValidation = components['schemas']['EInvoiceValidation'];

/** Standardul validatorului ANAF: 1 FACT1 (factură), 2 FCN (notă de credit UBL 381). */
export const EInvoiceStandard = { Fact1: 1, Fcn: 2 } as const;
export type EInvoiceStandardValue = (typeof EInvoiceStandard)[keyof typeof EInvoiceStandard];

/** Standardul potrivit XML-ului: CreditNote (UBL 381) → FCN, altfel FACT1. */
export function standardOf(xml: string): EInvoiceStandardValue {
  return /<(?:\w+:)?CreditNote[\s>]/.test(xml) ? EInvoiceStandard.Fcn : EInvoiceStandard.Fact1;
}

export async function validateEInvoiceXml(standard: EInvoiceStandardValue, xml: string) {
  return unwrap(await api.POST('/api/integrations/anaf/xml/validate', { body: { standard, xml } }));
}

/** PDF-ul ANAF al XML-ului (validat sau doar pentru afișare), salvat în browser. */
export async function downloadEInvoicePdf(standard: EInvoiceStandardValue, xml: string, validate: boolean, fileName: string) {
  const blob = unwrap(await api.POST('/api/integrations/anaf/xml/pdf', { body: { standard, xml, validate }, parseAs: 'blob' }));
  saveBlob(blob, fileName);
}
