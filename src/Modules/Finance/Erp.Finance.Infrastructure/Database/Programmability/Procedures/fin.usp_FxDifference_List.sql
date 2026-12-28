CREATE OR ALTER PROCEDURE fin.usp_FxDifference_List
    @CompanyId     int,
    @From          date,
    @To            date,
    @Source        tinyint = NULL,
    @CurrencyCode  char(3) = NULL,
    @PartnerId     int = NULL,
    @Search        nvarchar(100) = NULL,
    @AfterDate     date = NULL,
    @AfterId       bigint = NULL,
    @Take          int = 500
AS
BEGIN
    -- Diferentele de curs realizate pe un interval (F4 10; macheta f4-02), cele mai noi intai, cu filtrele din fin.fn_FxDifferenceRows. Pe pagini (SP-10):
    -- @Take randuri de dupa ultimul rand citit (@AfterDate, @AfterId; NULL = prima pagina, cea aratata pe ecran). Totalurile: fin.usp_FxDifference_Totals.
    -- Marginea simpla pe data si RECOMPILE (SP-11) pornesc cautarea din index de la ultimul rand citit.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT TOP (@Take) x.Id, x.DifferenceDate, x.Source, x.PartnerId, x.PartnerName, x.Role, x.OpenItemId, x.DocumentNo, x.AllocationId, x.CounterDocumentNo,
        x.AccountCode, x.CounterAccountCode, x.CurrencyCode, x.ForeignAmount, x.CarryingAmountRon, x.SettlementAmountRon, x.DifferenceRon, x.GlAccountCode, x.IsIndexed,
        x.IsReversal, x.IsCorrection
    FROM fin.fn_FxDifferenceRows(@CompanyId, @From, @To, @Source, @CurrencyCode, @PartnerId, @Search) AS x
    WHERE (@AfterDate IS NULL OR x.DifferenceDate <= @AfterDate) AND (@AfterId IS NULL OR x.DifferenceDate < @AfterDate OR x.Id < @AfterId)
    ORDER BY x.DifferenceDate DESC, x.Id DESC
    OPTION (RECOMPILE);
END;
