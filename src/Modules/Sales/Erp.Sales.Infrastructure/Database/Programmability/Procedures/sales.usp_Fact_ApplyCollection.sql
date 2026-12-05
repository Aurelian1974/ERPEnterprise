CREATE OR ALTER PROCEDURE sales.usp_Fact_ApplyCollection
    @CompanyId    int,
    @AllocationId bigint,
    @InvoiceId    bigint,
    @AmountRon    decimal(19,4),
    @CollectedOn  date,
    @IsUndo       bit
AS
BEGIN
    -- Incasarea pe randurile de vanzare (02.03, V7 3.2, regula 5), din alocarile F3: suma alocata (cu TVA) se imparte pe randurile facturii dupa valoarea lor
    -- neta fata de totalul facturii, deci CollectedAmountRon e partea incasata din valoarea neta a randului. Pe o nota de credit suma vine cu semnul minus.
    -- Desfacerea alocarii scrie randul invers. Aceeasi alocare nu se aplica de doua ori.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    DECLARE @Total decimal(19,4) = (SELECT TotalAmountRon FROM sales.SalesInvoice WHERE Id = @InvoiceId AND CompanyId = @CompanyId);
    IF @Total IS NULL OR @Total = 0
       OR EXISTS (SELECT 1 FROM sales.SalesFactCollection AS c WITH (UPDLOCK, HOLDLOCK) JOIN sales.SalesFactLine AS f ON f.Id = c.FactLineId
                  WHERE f.InvoiceId = @InvoiceId AND c.AllocationId = @AllocationId AND c.IsUndo = @IsUndo)
    BEGIN
        COMMIT;
        RETURN;
    END;

    DECLARE @Sign int = CASE WHEN @IsUndo = 1 THEN -1 ELSE 1 END;
    DECLARE @Rows TABLE (FactLineId bigint NOT NULL PRIMARY KEY, AmountRon decimal(19,4) NOT NULL);
    INSERT INTO @Rows (FactLineId, AmountRon)
    SELECT f.Id, CONVERT(decimal(19,4), ROUND(@Sign * ABS(@AmountRon) * f.NetAmountRon / ABS(@Total), 4))
    FROM sales.SalesFactLine AS f WITH (UPDLOCK)
    WHERE f.InvoiceId = @InvoiceId AND f.AdjustmentOfLineId IS NULL AND f.NetAmountRon <> 0;

    INSERT INTO sales.SalesFactCollection (FactLineId, AllocationId, IsUndo, CollectedOn, AmountRon)
    SELECT FactLineId, @AllocationId, @IsUndo, @CollectedOn, AmountRon FROM @Rows;

    UPDATE f SET CollectedAmountRon = f.CollectedAmountRon + r.AmountRon
    FROM sales.SalesFactLine AS f JOIN @Rows AS r ON r.FactLineId = f.Id;

    COMMIT;
END;
GO
