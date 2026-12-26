import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

export type NotificationItem = components['schemas']['NotificationItemDto'];
export type NotificationList = components['schemas']['NotificationListDto'];

export const notificationKeys = { all: ['core', 'notifications'] as const };

/** Cat de des se reinnoieste insigna clopotelului (fara conexiuni permanente). */
export const notificationPollMs = 60_000;

/** Notificarile utilizatorului din firma curenta; lista veche ramane pe ecran cat timp se reincarca (UI-12). */
export function useNotifications(enabled: boolean) {
  return useQuery({
    queryKey: notificationKeys.all,
    enabled,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/notifications', { params: { query: { Take: 20 } }, signal })),
    refetchInterval: notificationPollMs,
    meta: { background: true },
    placeholderData: (previous) => previous,
  });
}

/** Marcarea ca citita (una sau toate); lista si insigna se reincarca dupa raspuns. */
export function useMarkNotificationsRead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async (id: number | null) =>
      id === null
        ? unwrap(await api.POST('/api/core/notifications/read-all'))
        : unwrap(await api.POST('/api/core/notifications/{id}/read', { params: { path: { id } } })),
    onSettled: () => queryClient.invalidateQueries({ queryKey: notificationKeys.all }),
  });
}
