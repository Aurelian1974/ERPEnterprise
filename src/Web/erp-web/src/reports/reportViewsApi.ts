import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { forCompany, unwrap } from '../api/problem';
import type { components } from '../api/schema';

export type ReportView = components['schemas']['ReportViewDto'];

export const reportViewKeys = {
  all: ['core', 'report-views'] as const,
  report: (reportCode: string) => ['core', 'report-views', reportCode] as const,
  roles: (companyId: number) => ['core', 'report-views', 'share-roles', companyId] as const,
};

/** Vizualizarile proprii si cele partajate ale unui raport; lista veche ramane pe ecran cat timp se reincarca (UI-12). */
export function useReportViews(reportCode: string) {
  return useQuery({
    queryKey: reportViewKeys.report(reportCode),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/report-views', { params: { query: { ReportCode: reportCode } }, signal })),
    placeholderData: (previous) => previous,
  });
}

/** Rolurile cu care se poate partaja; cerute numai cand utilizatorul deschide partajarea (cere dreptul de vizualizare a rolurilor). */
export function useShareRoles(companyId: number, enabled: boolean) {
  return useQuery({
    queryKey: reportViewKeys.roles(companyId),
    enabled,
    retry: false,
    queryFn: async ({ signal }) =>
      unwrap(await api.GET('/api/core/roles/matrix', { params: { query: { CompanyId: companyId } }, signal, ...forCompany(companyId) })).roles,
  });
}

export interface SaveView {
  readonly id: number | null;
  readonly reportCode: string;
  readonly name: string;
  readonly filtersJson: string;
  readonly sharedWithRoleId: number | null;
  readonly isDefault: boolean;
  readonly rowVersion: string | null;
}

/** Salvarea (creare sau suprascriere) si stergerea; lista se reincarca dupa raspuns. */
export function useReportViewActions(reportCode: string) {
  const queryClient = useQueryClient();
  const refresh = () => queryClient.invalidateQueries({ queryKey: reportViewKeys.report(reportCode) });
  const save = useMutation({
    mutationFn: async (view: SaveView) =>
      unwrap(
        await api.PUT('/api/core/report-views', {
          body: { ...view, columnsJson: null, sortJson: null },
        }),
      ),
    onSuccess: refresh,
  });
  const remove = useMutation({
    mutationFn: async (id: number) => unwrap(await api.DELETE('/api/core/report-views/{id}', { params: { path: { id } } })),
    onSuccess: refresh,
  });
  return { save, remove };
}

/** Starea unui raport din JSON-ul salvat; un JSON stricat sau de alta forma nu strica ecranul (se ignora). */
export function parseViewState<T>(json: string | null | undefined, valid: (value: unknown) => value is T): T | undefined {
  if (json === null || json === undefined) return undefined;
  try {
    const value: unknown = JSON.parse(json);
    return valid(value) ? value : undefined;
  } catch {
    return undefined;
  }
}
