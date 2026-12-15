import { useQuery } from '@tanstack/react-query';
import { api } from '../api/client';
import { saveBlob } from '../api/download';
import { unwrap } from '../api/problem';
import type { components } from '../api/schema';

// Mijloace fixe › etichetele (02.15 M2 3.10, pasul M2.7g): PDF (pagini A4 de etichete) sau ZPL (imprimanta de etichete), in formatul grupei fisei;
// fiecare tiparire intra in jurnalul fisei (cine, cand, cate, retiparire).

export type AssetLabelPrint = components['schemas']['AssetLabelPrintDto'];

/** Iesirea etichetelor (LabelOutput pe server): 1 PDF, 2 ZPL. */
export type LabelOutput = 1 | 2;

/** Statusurile fisei pentru care se tiparesc etichete: active, cu numar de inventar. */
export const canLabel = (status: number) => status >= 1 && status <= 4;

/** Exemplarele cerute, intre 1 si 100; altfel undefined. */
export function copiesOf(text: string): number | undefined {
  const value = Number(text.trim());
  return Number.isInteger(value) && value >= 1 && value <= 100 ? value : undefined;
}

/** Numele fisierului salvat: eticheta fisei sau etichetele unei liste. */
export function labelFileName(inventoryNumbers: readonly string[], output: LabelOutput): string {
  const extension = output === 2 ? 'zpl' : 'pdf';
  return inventoryNumbers.length === 1 && inventoryNumbers[0] !== undefined
    ? `eticheta-${inventoryNumbers[0].replace(/\s+/g, '-')}.${extension}`
    : `etichete-${String(inventoryNumbers.length)}.${extension}`;
}

export const labelKeys = {
  history: (assetId: number) => ['fixed-assets', 'assets', 'labels', assetId] as const,
};

export function useLabelHistory(assetId: number) {
  return useQuery({
    queryKey: labelKeys.history(assetId),
    queryFn: async ({ signal }) => unwrap(await api.GET('/api/fixed-assets/assets/{id}/labels', { params: { path: { id: assetId } }, signal })),
  });
}

/** Etichetele obiectelor de inventar (plan 5.1, E9b), în același format ca la mijloacele fixe; codul e codul poziției din lista de inventar. */
export async function printInUseLabels(recordIds: readonly number[], codes: readonly string[], output: LabelOutput, copies: number) {
  const blob = unwrap(
    await api.POST('/api/fixed-assets/in-use/labels', {
      body: { recordIds: [...recordIds], output, copies, labelFormatId: null },
      parseAs: 'blob',
    }),
  );
  saveBlob(blob, labelFileName(codes, output));
}

export async function printLabels(assetIds: readonly number[], inventoryNumbers: readonly string[], output: LabelOutput, copies: number) {
  const blob = unwrap(
    await api.POST('/api/fixed-assets/assets/labels', {
      body: { assetIds: [...assetIds], output, copies, labelFormatId: null },
      parseAs: 'blob',
    }),
  );
  saveBlob(blob, labelFileName(inventoryNumbers, output));
}
