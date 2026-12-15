CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_FindBySource
    @CompanyId           int,
    @SourceDocumentType  varchar(40),
    @SourceDocumentId    bigint
AS
BEGIN
    -- Iesirea validata a unui document sursa (02.15 M5 3.2, pasul M5.3): factura FV-MF stornata cauta iesirea ei IMF-VZ. Nimic daca nu exista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (1) Id
    FROM fa.AssetDisposal
    WHERE CompanyId = @CompanyId AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND Status = 3
    ORDER BY Id DESC;
END;
