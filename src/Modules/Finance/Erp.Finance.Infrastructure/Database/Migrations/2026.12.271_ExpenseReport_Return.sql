-- Intoarcerea decontului de cheltuieli in ciorna (02.02, F1 3.7 regula 6): cine, cand si de ce. Datele raman pe ciorna pana la urmatoarea trimitere;
-- istoricul complet e in audit (Fin.ExpenseReport.Reject, Fin.ExpenseReport.Withdraw).
ALTER TABLE fin.ExpenseReport
    ADD ReturnedAt   datetime2(3)  NULL,
        ReturnedBy   int           NULL,
        ReturnReason nvarchar(500) NULL;
GO

ALTER TABLE fin.ExpenseReport
    ADD CONSTRAINT CK_ExpenseReport_Return CHECK (ReturnedAt IS NULL OR (Status = 1 AND ReturnedBy IS NOT NULL AND ReturnReason IS NOT NULL));
