import { useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { problemMessage, unwrap } from '../api/problem';
import type { components } from '../api/schema';
import { useNotifier } from '../components/Notifier';
import { useExclusive } from '../components/useExclusive';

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

/**
 * Marcarea ca citita (una sau toate, cu `null`); lista si insigna se reincarca dupa raspuns, si dupa un refuz. Nu blocheaza zona de lucru: porneste
 * din antet, care ramane activ, si nu schimba nimic pe ecranul deschis. Reusita se vede in insigna, deci se anunta numai eroarea.
 */
export function useMarkNotificationsRead() {
  const exclusive = useExclusive({ blocksScreen: false });
  const queryClient = useQueryClient();
  const { notify } = useNotifier();
  const [busy, setBusy] = useState(false);
  const mark = exclusive(async (id: number | null) => {
    setBusy(true);
    try {
      if (id === null) {
        unwrap(await api.POST('/api/core/notifications/read-all'));
      } else {
        unwrap(await api.POST('/api/core/notifications/{id}/read', { params: { path: { id } } }));
      }
    } catch (e) {
      notify(problemMessage(e), 'error');
    } finally {
      await queryClient.invalidateQueries({ queryKey: notificationKeys.all });
      setBusy(false);
    }
  });
  return { busy, mark };
}
