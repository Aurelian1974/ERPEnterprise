CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Reverse
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @RowVersion    binary(8) = NULL,
    @ReversalDate  date,
    @Reason        nvarchar(500),
    @FromInvoice   bit = 0,
    @Late          bit = 0
AS
BEGIN
    -- Stornarea iesirii (02.15 M5 2 regula 6), in tranzactia aplicatiei (SP-03): luna deschisa o verifica aplicatia; fara amortizare validata dupa
    -- iesire pentru luna ei sau una ulterioara (65690). Vanzarea si transferul in grup se storneaza numai prin stornarea facturii (@FromInvoice = 1,
    -- 65610), fara versiune. Randurile jurnalului scrise de iesire (cota lunii, DISPOSAL) se inverseaza; fisele revin in starea dinainte, iar
    -- conservarea inchisa la iesire se redeschide. Stornarea facturii cu luna iesirii inchisa (@Late, decis de aplicatie) sau cu amortizarea validata
    -- dupa iesire (M5 4.5) reface fisa in luna stornarii: randurile DISPOSAL se inverseaza cu data lunii stornarii, iar cota lunii iesirii ramane
    -- (lunile dintre ele le recupereaza AML-ul lunii stornarii). Intoarce valorile liniilor, apoi RowVersion si IsLate.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Kind varchar(12), @Date date, @ValidatedAt datetime2(3);
    SELECT @Status = Status, @Current = RowVersion, @Kind = DisposalKind, @Date = DocumentDate, @ValidatedAt = ValidatedAt
    FROM fa.AssetDisposal WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Ieșirea nu există în firma curentă.', 1;
    IF @Status <> 3
        THROW 65405, N'Se stornează numai o ieșire validată.', 1;
    IF @FromInvoice = 0 AND @Kind IN ('SALE', 'GROUP')
        THROW 65610, N'Ieșirea prin vânzare se stornează numai prin stornarea facturii, în Vânzări.', 1;
    IF @FromInvoice = 0 AND (@RowVersion IS NULL OR @Current <> @RowVersion)
        THROW 65016, N'Ieșirea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;
    IF @ReversalDate < @Date
        THROW 65406, N'Data stornării nu poate fi înaintea datei ieșirii.', 1;
    IF @Late = 1 AND @FromInvoice = 0
        THROW 65406, N'Ieșirea cu luna închisă se reface în luna stornării numai la stornarea facturii.', 1;

    DECLARE @Month date = DATEFROMPARTS(YEAR(@Date), MONTH(@Date), 1);
    DECLARE @ReversalMonth date = DATEFROMPARTS(YEAR(@ReversalDate), MONTH(@ReversalDate), 1);
    IF @Late = 0 AND EXISTS (SELECT 1 FROM fa.DepreciationRun WITH (UPDLOCK, HOLDLOCK)
                             WHERE CompanyId = @CompanyId AND Status = 3 AND PeriodMonth >= @Month AND ValidatedAt > @ValidatedAt)
    BEGIN
        IF @FromInvoice = 1 AND @ReversalMonth > @Month
            SET @Late = 1;
        ELSE
            THROW 65690, N'După ieșire s-a validat amortizarea lunii ei sau a unei luni ulterioare; ieșirea nu se mai stornează.', 1;
    END;
    IF @Late = 1 AND @ReversalMonth <= @Month
        THROW 65406, N'Cu luna ieșirii închisă, stornarea se face într-o lună ulterioară.', 1;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, UnitsDelta,
        MonthsDelta, DocumentType, DocumentId, DocumentLineId, CreatedBy)
    SELECT g.AssetId, g.BookCode, CASE WHEN @Late = 1 THEN @ReversalMonth ELSE g.PeriodDate END, g.MovementType, -g.GrossDelta, -g.DepreciationDelta, -g.ImpairmentDelta, -g.ReserveDelta, -g.UnitsDelta,
           -g.MonthsDelta, g.DocumentType, g.DocumentId, g.DocumentLineId, @UserId
    FROM fa.AssetLedger AS g
    WHERE g.DocumentType = 'FixedAssets.AssetDisposal' AND g.DocumentId = @Id AND (@Late = 0 OR g.MovementType <> 'DEPRECIATION');

    UPDATE a
    SET Status = l.PriorAssetStatus, DisposalDate = NULL, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK)
    JOIN fa.AssetDisposalLine AS l ON l.AssetId = a.Id AND l.AssetDisposalId = @Id;

    UPDATE c
    SET IsOpen = 1
    FROM fa.AssetConservationLine AS c
    JOIN fa.AssetDisposalLine AS l ON l.ConservationLineId = c.Id
    WHERE l.AssetDisposalId = @Id;

    UPDATE fa.AssetDisposalLine SET IsPosted = 0 WHERE AssetDisposalId = @Id;

    UPDATE fa.AssetDisposal
    SET Status = 8, ReversalDate = @ReversalDate, ReversalReason = @Reason, ReversedAt = SYSUTCDATETIME(), ReversedBy = @UserId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    EXEC fa.usp_AssetDisposal_Effects @Id = @Id;

    SELECT RowVersion, @Late AS IsLate FROM fa.AssetDisposal WHERE Id = @Id;
END;
