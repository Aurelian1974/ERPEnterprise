CREATE OR ALTER PROCEDURE fin.usp_OpenItem_SetPaymentBlockBySource
    @CompanyId          int,
    @SourceDocumentType varchar(50),
    @SourceDocumentId   bigint,
    @Role               tinyint,
    @IsBlocked          bit,
    @UserId             int
AS
BEGIN
    -- Blocarea la plata a partidei unei facturi dupa documentul ei sursa (F3 3.1; Achizitii A5 4.4): pentru consumatorii evenimentelor modulelor, fara versiunea partidei.
    -- Idempotenta; fara partida (evenimentul facturii n-a fost inca procesat) nu face nimic.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fin.OpenItem
    SET IsBlockedForPayment = @IsBlocked, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE CompanyId = @CompanyId AND SourceDocumentType = @SourceDocumentType AND SourceDocumentId = @SourceDocumentId AND Role = @Role
      AND IsBlockedForPayment <> @IsBlocked;
END;
