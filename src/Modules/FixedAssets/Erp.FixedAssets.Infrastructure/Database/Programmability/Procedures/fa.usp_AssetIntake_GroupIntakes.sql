CREATE OR ALTER PROCEDURE fa.usp_AssetIntake_GroupIntakes
    @CompanyId  int,
    @PartnerId  int
AS
BEGIN
    -- Intrarile MFI-GRP (comportamentul Intake.IntraGroup) ciorna sau validate ale firmei, de la partenerul dat (firma vanzatoare din grup), cu numarul FV-MF
    -- in SourceDocumentRef (02.15 M5 3.6, pasul M5.8): factura de furnizor a firmei primitoare se leaga de ele dupa partener si numar, ca sa nu intre de doua ori.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.Id, i.Number, i.[Status], i.SourceDocumentRef
    FROM fa.AssetIntake AS i
    JOIN core.TransactionType AS t ON t.Id = i.TransactionTypeId
    WHERE i.CompanyId = @CompanyId AND i.PartnerId = @PartnerId AND t.Behavior = N'Intake.IntraGroup' AND i.[Status] IN (1, 2)
      AND i.SourceDocumentRef IS NOT NULL
    ORDER BY i.Id;
END;
