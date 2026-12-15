CREATE OR ALTER PROCEDURE fin.usp_Saft_ReadSourceEntries
    @CompanyId           int,
    @DocumentTypePrefix  varchar(50)
AS
BEGIN
    -- Numarul notei validate a fiecarui document sursa al unui modul (D406 active, 02.15 M7.6): TransactionID al tranzactiilor cu active trimite la nota
    -- din GeneralLedgerEntries (acelasi numar ca acolo: Number, altfel Id). Prima nota a documentului, daca are mai multe.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT e.SourceDocumentType, e.SourceDocumentId, CAST(MIN(COALESCE(e.Number, e.Id)) AS varchar(20)) AS EntryNumber
    FROM fin.JournalEntry AS e
    WHERE e.CompanyId = @CompanyId AND e.SourceDocumentType LIKE @DocumentTypePrefix + '%' AND e.SourceDocumentId IS NOT NULL AND e.Number IS NOT NULL
    GROUP BY e.SourceDocumentType, e.SourceDocumentId;
END;
