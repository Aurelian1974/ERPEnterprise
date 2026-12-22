CREATE OR ALTER PROCEDURE fin.usp_OpenItem_SetIndex
    @CompanyId          int,
    @Id                 bigint,
    @IndexCurrencyCode  char(3),
    @IndexedAmount      decimal(19,2)
AS
BEGIN
    -- Valuta si suma de referinta ale unei facturi in lei indexate (F4 3.1, 4.2 pasul 1), cu semnul partidei; restul de referinta e proportional
    -- cu restul in lei. Moneda de referinta trebuie sa existe si sa nu fie RON (51021).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    -- Zecimalele valorii si modul de rotunjire din politica firmei (NET-14, R112); firma lipsa = politica implicita.
    DECLARE @AmountDecimals tinyint = 2, @RoundingMode tinyint = 1;
    SELECT @AmountDecimals = AmountDecimals, @RoundingMode = RoundingMode FROM core.fn_CompanyRounding(@CompanyId);

    IF @IndexCurrencyCode = 'RON' OR NOT EXISTS (SELECT 1 FROM core.Currency WHERE Code = @IndexCurrencyCode) OR @IndexedAmount <= 0
        THROW 51021, N'Valuta de indexare nu este validă.', 1;

    UPDATE fin.OpenItem
    SET IndexCurrencyCode = @IndexCurrencyCode, IndexedAmount = SIGN(Amount) * @IndexedAmount,
        IndexedOpenAmount = (SELECT CAST(rnd.Amount AS decimal(19,2)) FROM core.fn_RoundMagnitude(SIGN(Amount) * @IndexedAmount * OpenAmount / Amount, @AmountDecimals, @RoundingMode) AS rnd)
    WHERE Id = @Id AND CompanyId = @CompanyId AND CurrencyCode = 'RON';
END;
