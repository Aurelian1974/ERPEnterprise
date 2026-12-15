CREATE OR ALTER PROCEDURE fin.usp_JournalEntry_Header
    @Id  bigint
AS
BEGIN
    -- SP-25, exceptie: pas intern: citeste nota abia scrisa in aceeasi tranzactie (inchiderea de luna si de an), cu Id-ul intors de procedura care a scris-o.
    -- Antetul unei note dupa validare sau storno, pentru evenimentul NotaContabilaValidata (C2 5.1).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT e.Id, e.CompanyId, j.Code AS JournalCode, e.Number, e.AccountingDate, e.SourceKind, e.SourceDocumentType, e.SourceDocumentId, e.TotalDebit,
           e.RowVersion
    FROM fin.JournalEntry AS e JOIN fin.Journal AS j ON j.Id = e.JournalId
    WHERE e.Id = @Id;
END;
