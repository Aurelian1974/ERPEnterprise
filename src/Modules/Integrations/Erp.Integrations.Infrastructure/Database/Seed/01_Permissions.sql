-- Catalogul permisiunilor Integrarilor ANAF (02.14, 8): coduri tehnice fixe „Intg.*”, comparate exact (SQL-21). MERGE pe Code (MIG-06);
-- seed-ul intg ruleaza dupa cel al Nucleului si inaintea Finantelor si Vanzarilor (ordinea modulelor).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.Permission AS target
USING (VALUES
    (N'Intg.Connection.View',   N'Conexiunile ANAF (fără secrete), firmele deservite și starea token-urilor'),
    (N'Intg.Connection.Manage', N'Crearea și modificarea conexiunilor ANAF, autorizarea, serviciile pe firmă și setările integrărilor'),
    (N'Intg.Message.View',      N'Jurnalul mesajelor SPV și al cererilor către ANAF, descărcarea arhivelor'),
    (N'Intg.Message.Retry',     N'Reîncercarea unei cereri abandonate, sincronizarea inboxului, redescărcarea unui mesaj'),
    (N'Intg.Validator.Use',     N'Validarea la ANAF și PDF-ul ANAF pentru un XML încărcat')
) AS source (Code, Description)
ON target.Code = source.Code
WHEN MATCHED AND target.Description <> source.Description THEN
    UPDATE SET Description = source.Description, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Description, CreatedBy)
    VALUES (source.Code, N'Intg', source.Description, 1);
