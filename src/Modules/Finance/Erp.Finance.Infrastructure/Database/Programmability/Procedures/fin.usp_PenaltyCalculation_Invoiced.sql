CREATE OR ALTER PROCEDURE fin.usp_PenaltyCalculation_Invoiced
    @CompanyId      int,
    @CalculationId  int,
    @PartnerId      int,
    @CurrencyCode   char(3),
    @OpenItemId     bigint,
    @UserId         int
AS
BEGIN
    -- Factura de penalitati validata (F3 4.7 pasul 3): leaga partida facturii de calcul, pe partener si moneda (o data; reluarea nu schimba nimic), iar calculul
    -- aprobat trece in Facturat (3) cand fiecare grup (partener, moneda) al liniilor lui are factura. Un calcul inexistent, al altei firme sau neaprobat
    -- nu se schimba (consumatorul nu esueaza pe o factura legata gresit).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint;
    SELECT @Status = Status FROM fin.PenaltyCalculation WITH (UPDLOCK, ROWLOCK) WHERE Id = @CalculationId AND CompanyId = @CompanyId;
    IF @Status IS NULL OR @Status NOT IN (2, 3)
        RETURN;

    IF NOT EXISTS (SELECT 1 FROM fin.PenaltyCalculationInvoice WHERE CalculationId = @CalculationId AND PartnerId = @PartnerId AND CurrencyCode = @CurrencyCode)
        INSERT INTO fin.PenaltyCalculationInvoice (CalculationId, PartnerId, CurrencyCode, OpenItemId, CreatedBy)
        VALUES (@CalculationId, @PartnerId, @CurrencyCode, @OpenItemId, @UserId);

    IF @Status = 2 AND NOT EXISTS (
        SELECT 1 FROM fin.PenaltyCalculationLine AS l
        WHERE l.CalculationId = @CalculationId
          AND NOT EXISTS (SELECT 1 FROM fin.PenaltyCalculationInvoice AS i
                          WHERE i.CalculationId = l.CalculationId AND i.PartnerId = l.PartnerId AND i.CurrencyCode = l.CurrencyCode))
        UPDATE fin.PenaltyCalculation SET Status = 3, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @CalculationId;
END;
