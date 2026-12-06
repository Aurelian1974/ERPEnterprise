import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { api } from '../api/client';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

export type ApproverSubstitute = components['schemas']['ApproverSubstituteDto'];
export type SaveSubstitute = components['schemas']['SaveApproverSubstitute'];

export const substituteKeys = {
  all: ['core', 'approver-substitutes'] as const,
  user: (userId: number) => ['core', 'approver-substitutes', userId] as const,
};

/** Inlocuitorii unui aprobator; lista veche ramane pe ecran cat se reincarca (UI-12). */
export function useSubstitutes(userId: number, enabled: boolean) {
  return useQuery({
    queryKey: substituteKeys.user(userId),
    enabled,
    placeholderData: keepPreviousData,
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/core/approver-substitutes', { params: { query: { UserId: userId } }, signal })),
  });
}

export function useSubstituteActions() {
  const queryClient = useQueryClient();
  const refresh = () => queryClient.invalidateQueries({ queryKey: substituteKeys.all });
  const save = useMutation({
    mutationFn: async (body: SaveSubstitute) => unwrap(await api.PUT('/api/core/approver-substitutes', { body })),
    onSuccess: refresh,
  });
  const remove = useMutation({
    mutationFn: async (id: number) => unwrap(await api.DELETE('/api/core/approver-substitutes/{id}', { params: { path: { id } } })),
    onSuccess: refresh,
  });
  return { save, remove };
}
