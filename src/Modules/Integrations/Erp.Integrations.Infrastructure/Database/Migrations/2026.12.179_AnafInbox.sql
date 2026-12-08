-- 02.14 I3 (e-Factura primita): starea sincronizarii inboxului pe firma, pentru reluare si alerta „Sincronizarea inboxului esueaza” (4.8): rularile esuate
-- la rand, ultima eroare si ultima rulare. Mesajele SPV se cauta pe firma, sens si stare (ecranul i2-01, alerta mesajelor nedescarcate).
ALTER TABLE intg.AnafCompany ADD
    InboxFailures  int            NOT NULL CONSTRAINT DF_AnafCompany_InboxFailures DEFAULT (0),
    InboxLastError nvarchar(1000) NULL,
    InboxLastRunAt datetime2(3)   NULL;
GO

CREATE INDEX IX_AnafMessage_Status ON intg.AnafMessage (Status, CreatedAt) INCLUDE (CompanyId, Kind);
