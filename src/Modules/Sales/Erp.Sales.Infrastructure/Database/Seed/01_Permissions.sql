-- Catalogul permisiunilor Vanzarilor (02.03, V1 8): coduri tehnice fixe „Sales.*”, comparate exact (SQL-21). MERGE pe Code (MIG-06);
-- seed-ul sales ruleaza dupa cel al Nucleului (ordinea modulelor). Permisiunile partilor V2–V7 se adauga cu partile lor (V2.1: preturile).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Permission AS target
USING (VALUES
    (N'Sales.CustomerTerms.View',    N'Condițiile comerciale ale clienților în firmă și punctele de livrare'),
    (N'Sales.CustomerTerms.Manage',  N'Modificarea condițiilor comerciale ale clienților, inclusiv limita de credit'),
    (N'Sales.Customer.Block',        N'Blocarea și deblocarea clientului pentru comenzi și livrări noi'),
    (N'Sales.Credit.Release',        N'Deblocările unice ale limitei de credit și ale restanțelor'),
    (N'Sales.Credit.ViewExposure',   N'Soldul și expunerea clientului (agenții doar pe portofoliul lor)'),
    (N'Sales.CustomerItem.Manage',   N'Catalogul clientului și listarea articolelor'),
    (N'Sales.Agent.Manage',          N'Agenții, echipele, zonele și portofoliile'),
    (N'Sales.Document.ChangeAgent',  N'Schimbarea agentului propus pe un document de vânzare'),
    (N'Sales.Return.WithoutSource',  N'Retur de la client fără aviz sursă'),
    (N'Sales.Nomenclature.Manage',   N'Grupele comerciale, canalele, modurile de livrare și motivele'),
    (N'Sales.Settings.Manage',       N'Setările de vânzări ale firmei'),
    (N'Sales.PriceList.View',        N'Listele de prețuri și istoricul prețurilor'),
    (N'Sales.PriceList.Manage',      N'Listele de prețuri; liniile direct doar pe listele fără aprobare și pe liniile viitoare'),
    (N'Sales.PriceChange.Prepare',   N'Pregătirea modificărilor de preț'),
    (N'Sales.PriceChange.Approve',   N'Aprobarea modificărilor de preț (nu pe cele pregătite de sine)'),
    (N'Sales.Price.Override',        N'Scrierea prețului unitar pe linie (preț negociat, preț lipsă)'),
    (N'Sales.Price.ChangeList',      N'Schimbarea listei de prețuri pe o ciornă'),
    (N'Sales.Price.ViewCost',        N'Costul și marja pe linii și în rapoarte'),
    (N'Sales.Quote.View',            N'Ofertele către clienți (agenții doar pe portofoliul lor)'),
    (N'Sales.Quote.Edit',            N'Ofertele: ciorna, reviziile, acceptarea și pierderea'),
    (N'Sales.Quote.Send',            N'Trimiterea ofertei la client (email sau predare)'),
    (N'Sales.Quote.Cancel',          N'Anularea ofertei'),
    (N'Sales.Quote.Reserve',         N'Rezervarea provizorie a mărfii pe ofertă'),
    (N'Sales.Order.View',            N'Comenzile clienților (agenții doar pe portofoliul lor)'),
    (N'Sales.Order.Edit',            N'Comenzile: ciorna, comanda din ofertă și reviziile'),
    (N'Sales.Order.Confirm',         N'Confirmarea comenzii (creditul, avansul, rezervarea și data promisă)'),
    (N'Sales.Order.Cancel',          N'Anularea comenzii'),
    (N'Sales.Order.CloseLine',       N'Închiderea manuală a restului unei linii și redeschiderea'),
    (N'Sales.Order.PromiseOverride', N'Data promisă scrisă de mână, mai devreme decât calculul sau fără acoperire'),
    (N'Sales.Order.Import',          N'Importul comenzilor (Excel, CSV, UBL, EDIFACT) și rezolvarea liniilor nepotrivite'),
    (N'Sales.Order.ReleaseAdvanceHold', N'Eliberarea comenzii oprite pentru avans, fără încasare, cu motiv'),
    (N'Sales.Approval.Value',        N'Aprobarea ofertelor și comenzilor pe valoare, în limita nivelului'),
    (N'Sales.Proforma.View',         N'Proformele către clienți'),
    (N'Sales.Proforma.Edit',         N'Proformele: ciorna, din comandă sau ofertă, avansul'),
    (N'Sales.Proforma.Issue',        N'Emiterea și trimiterea proformei'),
    (N'Sales.Proforma.Cancel',       N'Anularea proformei'),
    (N'Sales.Proforma.LinkPayment',  N'Legarea încasărilor de proformă'),
    (N'Sales.DeliveryNote.View',     N'Avizele de însoțire a mărfii'),
    (N'Sales.DeliveryNote.Edit',     N'Avizele: ciorna, din comandă sau fără comandă'),
    (N'Sales.DeliveryNote.Validate', N'Validarea avizului: numărul fiscal, ieșirea din stoc și consumul rezervării'),
    (N'Sales.DeliveryNote.Reverse',  N'Stornarea avizului nefacturat, inclusiv refuzul la livrare'),
    (N'Sales.DeliveryNote.Confirm',  N'Confirmarea livrării: avizul semnat, cantitățile primite și refuzul'),
    (N'Sales.DeliveryOrder.View',    N'Dispozițiile de livrare'),
    (N'Sales.DeliveryOrder.Edit',    N'Dispozițiile de livrare: ciorna, din comenzi'),
    (N'Sales.DeliveryOrder.Release', N'Lansarea, retragerea și anularea dispoziției, cu rezervarea pe loturi'),
    (N'Sales.DeliveryOrder.Pick',    N'Înregistrarea cantităților pregătite și a diferențelor'),
    (N'Sales.DeliveryPlan.Manage',   N'Planurile de livrare, vehiculele și plecarea'),
    (N'Sales.ETransport.Manage',     N'Codurile UIT (cererea, corecția, anularea) și regulile e-Transport'),
    (N'Sales.Consignment.Manage',    N'Consignația: avizele, rapoartele de consum și stocul la client'),
    (N'Sales.Invoice.View',          N'Facturile de vânzare (agenții doar pe portofoliul lor)'),
    (N'Sales.Invoice.Edit',          N'Facturile: ciorna din avize, din comandă, fără sursă, cu livrare'),
    (N'Sales.Invoice.Validate',      N'Validarea facturii: numărul fiscal, legăturile și trimiterea spre contare și e-Factura'),
    (N'Sales.Invoice.Mass',          N'Facturarea în masă'),
    (N'Sales.Invoice.Advance',       N'Facturile de avans și regularizarea avansurilor'),
    (N'Sales.Invoice.WithDelivery',  N'Factura cu livrare (cere și drepturile de stoc pe gestiune)'),
    (N'Sales.Invoice.ViewCost',      N'Costul și marja pe factură'),
    (N'Sales.BillingPlan.Manage',    N'Planurile de facturare recurentă'),
    (N'Sales.EInvoice.View',         N'Starea e-Factura a facturilor'),
    (N'Sales.EInvoice.Resubmit',     N'Retrimiterea facturii în e-Factura'),
    (N'Sales.EInvoice.Correct',      N'Corecția datelor nefiscale după respingerea ANAF')
) AS source (Code, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.Description <> source.Description THEN
    UPDATE SET Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Description, CreatedBy) VALUES (source.Code, N'Sales', source.Description, 1);
