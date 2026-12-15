CREATE OR ALTER PROCEDURE intg.usp_AnafMessage_SpvInvoices
    @CompanyId int,
    @Kind      char(1),
    @From      datetime2(3),
    @To        datetime2(3)
AS
BEGIN
    -- Facturile e-Factura din SPV ale firmei pentru Finante (02.14, 4.6; I5): mesajele primite (P) sau trimise validate (T) descarcate, cu ZIP-ul;
    -- fereastra e dupa momentul ANAF, iar data emiterii din XML o filtreaza apelantul. Fara limita de randuri (comparatia P300 cere toata perioada).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Kind NOT IN ('P', 'T')
        THROW 55401, N'Facturile SPV sunt mesajele P sau T.', 1;

    SELECT m.Id, m.AnafId, m.UploadIndex, m.ZipAttachmentId
    FROM intg.AnafMessage AS m
    WHERE m.CompanyId = @CompanyId AND m.Kind = @Kind AND m.ZipAttachmentId IS NOT NULL
      AND m.CreatedAtAnaf >= @From AND m.CreatedAtAnaf < @To
    ORDER BY m.CreatedAtAnaf, m.Id;
END;
