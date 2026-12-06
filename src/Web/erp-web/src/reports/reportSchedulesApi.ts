import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { formatDate, timeZone } from '../format/date';

export type ReportSchedule = components['schemas']['ReportScheduleDto'];
export type SaveSchedule = components['schemas']['SaveReportSchedule'];

/** Frecventele programarii (02.01, 3.5) si formatele fisierului, cum le asteapta serverul. */
export const Frequency = { Daily: 1, Weekly: 2, Monthly: 3 } as const;
export const FileFormat = { Excel: 1, Csv: 2, Pdf: 3 } as const;

/** Rezultatul ultimei rulari: 1 trimis, 2 omis (fara randuri), 3 trimis partial, 4 esuat. */
export const RunStatus = { Sent: 1, Skipped: 2, Partial: 3, Failed: 4 } as const;

export const scheduleKeys = {
  all: ['core', 'report-schedules'] as const,
  view: (viewId: number) => ['core', 'report-schedules', viewId] as const,
};

/** Programarile proprii ale unei vizualizari; lista veche ramane pe ecran cat timp se reincarca (UI-12). */
export function useReportSchedules(viewId: number, enabled: boolean) {
  return useQuery({
    queryKey: scheduleKeys.view(viewId),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/report-schedules', { params: { query: { ReportViewId: viewId } }, signal })),
  });
}

export function useScheduleActions() {
  const queryClient = useQueryClient();
  const refresh = () => queryClient.invalidateQueries({ queryKey: scheduleKeys.all });
  const save = useMutation({
    mutationFn: async (body: SaveSchedule) => unwrap(await api.PUT('/api/core/report-schedules', { body })),
    onSuccess: refresh,
  });
  const setActive = useMutation({
    mutationFn: async (v: { readonly id: number; readonly isActive: boolean }) =>
      unwrap(await api.POST('/api/core/report-schedules/{id}/active', { params: { path: { id: v.id } }, body: { isActive: v.isActive } })),
    onSuccess: refresh,
  });
  const remove = useMutation({
    mutationFn: async (id: number) => unwrap(await api.DELETE('/api/core/report-schedules/{id}', { params: { path: { id } } })),
    onSuccess: refresh,
  });
  return { save, setActive, remove };
}

const dateTime = new Intl.DateTimeFormat('ro-RO', { timeZone, hour: '2-digit', minute: '2-digit' });

/** „zz.ll.aaaa HH:mm”, ora Romaniei, pentru un moment UTC de la server. */
export function scheduleTime(iso: string): string {
  const date = new Date(iso);
  return `${formatDate(date)} ${dateTime.format(date)}`;
}
