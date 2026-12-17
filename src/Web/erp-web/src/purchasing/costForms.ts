import { z } from 'zod';
import { t } from '../i18n';

// Formularele costurilor de import (02.04 A6, a6-02 și a6-03): aceleași condiții de formă ca validatorii serverului (ApplyImportCosts, AllocateLandedCost).

/** Componentele pe care le poate purta o linie de cost (1 e valoarea mărfii, a liniilor NIR-ului). */
export const COST_COMPONENTS = [2, 3, 4, 5, 6, 7, 8, 9] as const;
export const DEFAULT_COMPONENT = 9;

const component = z.number().int().min(2).max(9);

/** a6-02: DVI-ul și liniile de cost, fiecare cu componenta ei; liniile pot veni din mai multe facturi, deci factura numai le arată. */
export const importCostsSchema = z
  .object({
    declarationId: z.number().nullable(),
    invoiceId: z.number().nullable(),
    costLines: z.array(z.object({ invoiceLineId: z.number(), component })),
  })
  .superRefine((values, ctx) => {
    if (values.declarationId === null && values.costLines.length === 0) {
      ctx.addIssue({ code: 'custom', path: ['costLines'], message: t('purch.cost.need.source') });
    }
  });
export type ImportCostsForm = z.infer<typeof importCostsSchema>;

/** a6-03: liniile unei singure facturi de cost, repartizate pe unul sau mai multe NIR-uri; fără bază aleasă o propune serverul. */
export const landedCostSchema = z
  .object({
    invoiceId: z.number().nullable(),
    invoiceLineIds: z.array(z.number()),
    receiptIds: z.array(z.number()).min(1, t('purch.cost.need.receipts')),
    component: component.nullable(),
    basis: z.number().nullable(),
  })
  .superRefine((values, ctx) => {
    if (values.invoiceId === null) {
      ctx.addIssue({ code: 'custom', path: ['invoiceId'], message: t('purch.cost.need.invoice') });
    } else if (values.invoiceLineIds.length === 0) {
      ctx.addIssue({ code: 'custom', path: ['invoiceLineIds'], message: t('purch.cost.need.lines') });
    }
    if (values.component === null) {
      ctx.addIssue({ code: 'custom', path: ['component'], message: t('common.required') });
    }
  });
export type LandedCostForm = z.infer<typeof landedCostSchema>;

export const emptyImportCosts: ImportCostsForm = { declarationId: null, invoiceId: null, costLines: [] };
export const emptyLandedCost: LandedCostForm = { invoiceId: null, invoiceLineIds: [], receiptIds: [], component: 4, basis: null };
