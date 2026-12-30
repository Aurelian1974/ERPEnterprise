/** Ecranul documentului sursa al unei note (fisa contului, C5 3.3; macheta c5-02); numai documentele cu ecran propriu, altfel undefined. */
const PATHS: Readonly<Record<string, string>> = {
  'Sales.Invoice': '/vanzari/facturi/',
  'Sales.DeliveryNote': '/vanzari/avize/',
  'Sales.CustomerReturn': '/vanzari/retururi/',
  'Purchasing.SupplierInvoice': '/achizitii/facturi/',
  'Purchasing.GoodsReceipt': '/achizitii/receptii/',
  'Purchasing.ReceiptVat': '/achizitii/receptii/',
  'Purchasing.SupplierReturn': '/achizitii/retururi/',
  'Purchasing.ImportCustomsDeclaration': '/achizitii/dvi/',
};

export function sourceDocumentPath(type: string | null | undefined, id: number | null | undefined): string | undefined {
  if (type == null || id == null) {
    return undefined;
  }
  const prefix = Object.hasOwn(PATHS, type) ? PATHS[type] : undefined;
  return prefix === undefined ? undefined : `${prefix}${String(id)}`;
}

/** Nota in lista notelor contabile, deschisa in luna ei (parametrii nota si luna). */
export function entryPath(entryId: number, accountingDate: string): string {
  return `/finante/contabilitate/note?nota=${String(entryId)}&luna=${accountingDate.slice(0, 7)}`;
}
