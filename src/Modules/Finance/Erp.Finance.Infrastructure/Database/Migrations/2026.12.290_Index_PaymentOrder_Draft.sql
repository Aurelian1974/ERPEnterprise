-- Ordinele de plata in ciorna ale unei firme (02.02, F2 3.6; R245): cele care tin deja o factura se cauta la fiecare salvare, in Scadentar, in propuneri si
-- in prognoza de cash-flow (fin.fn_PaymentOrder_DraftedItems). Status 1 = ciorna.
CREATE INDEX IX_PaymentOrder_CompanyId_Draft ON fin.PaymentOrder (CompanyId) WHERE Status = 1;
