CREATE OR ALTER PROCEDURE fa.usp_AssetOperation_Check
    @Assets          fa.AssetIdList READONLY,
    @EffectiveDate   date,
    @DocumentType    varchar(40) = NULL,
    @DocumentId      bigint = NULL,
    @ValidatedAt     datetime2(3) = NULL
AS
BEGIN
    -- SP-25, exceptie: procedura interna: apelantul a filtrat documentul pe firma, in aceeasi tranzactie.
    -- Regulile comune ale operatiilor M4 (02.15 M4 2, decizia 2 a detalierii M4), apelate din validarea si stornarea fiecarui document, in tranzactia
    -- aplicatiei. La validare (@DocumentId NULL): luna efectului e dupa ultima luna amortizata (neta) a fiecarei fise (65402). La stornare: pe
    -- aceleasi fise nu exista, dupa validarea documentului, o alta operatie (jurnalul valorilor sau locul) sau o amortizare care sa nu fi fost
    -- stornata (65490). Starea fisei o verifica fiecare document, dupa felul lui (65401).
    -- Cifrele (SP-29): documentele (Status) 3 validat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Month date = DATEFROMPARTS(YEAR(@EffectiveDate), MONTH(@EffectiveDate), 1);

    IF @DocumentId IS NULL
    BEGIN
        DECLARE @Locked nvarchar(30) = (
            SELECT TOP (1) a.InventoryNumber
            FROM fa.AssetLedger AS g
            JOIN @Assets AS s ON s.Id = g.AssetId
            JOIN fa.Asset AS a ON a.Id = g.AssetId
            WHERE g.MovementType = 'DEPRECIATION' AND g.PeriodDate >= @Month
            GROUP BY a.InventoryNumber, g.AssetId, g.BookCode, g.PeriodDate
            HAVING SUM(CAST(g.MonthsDelta AS int)) <> 0 OR SUM(g.DepreciationDelta) <> 0
            ORDER BY a.InventoryNumber);
        IF @Locked IS NOT NULL
        BEGIN
            DECLARE @LockedMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Locked, N' are amortizarea validată în luna operației sau după ea; ',
                N'data efectului trebuie să fie într-o lună neamortizată.'));
            THROW 65402, @LockedMessage, 1;
        END;
        RETURN;
    END;

    -- Documentele ulterioare cu efect net (o amortizare validata si stornata are suma zero si nu blocheaza).
    DECLARE @Later nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM fa.AssetLedger AS g
        JOIN @Assets AS s ON s.Id = g.AssetId
        JOIN fa.Asset AS a ON a.Id = g.AssetId
        WHERE g.CreatedAt > @ValidatedAt AND NOT (g.DocumentType = @DocumentType AND g.DocumentId = @DocumentId)
        GROUP BY a.InventoryNumber, g.DocumentType, g.DocumentId
        HAVING SUM(g.GrossDelta) <> 0 OR SUM(g.DepreciationDelta) <> 0 OR SUM(g.ImpairmentDelta) <> 0 OR SUM(g.ReserveDelta) <> 0
            OR SUM(g.UnitsDelta) <> 0 OR SUM(CAST(g.MonthsDelta AS int)) <> 0
        ORDER BY a.InventoryNumber);
    IF @Later IS NULL
        SET @Later = (
            SELECT TOP (1) a.InventoryNumber
            FROM fa.AssetPlacement AS p
            JOIN @Assets AS s ON s.Id = p.AssetId
            JOIN fa.Asset AS a ON a.Id = p.AssetId
            WHERE p.CreatedAt > @ValidatedAt AND NOT (p.SourceDocumentType = @DocumentType AND p.SourceDocumentId = @DocumentId)
            ORDER BY a.InventoryNumber);
    -- Documentele de valoare fara sume nete (estimarea, reclasificarea, M4.6) se vad dupa validare, nu in jurnal.
    IF @Later IS NULL
        SET @Later = (
            SELECT TOP (1) a.InventoryNumber
            FROM fa.AssetValueChangeLine AS l
            JOIN fa.AssetValueChange AS d ON d.Id = l.AssetValueChangeId
            JOIN @Assets AS s ON s.Id = l.AssetId
            JOIN fa.Asset AS a ON a.Id = l.AssetId
            WHERE d.Status = 3 AND d.ValidatedAt > @ValidatedAt AND NOT (@DocumentType = 'FixedAssets.AssetValueChange' AND d.Id = @DocumentId)
            ORDER BY a.InventoryNumber);
    -- Conservarile (M4.7) nu scriu in jurnal: punerea sau repunerea validata ulterior pe aceleasi fise.
    IF @Later IS NULL
        SET @Later = (
            SELECT TOP (1) a.InventoryNumber
            FROM fa.AssetConservationLine AS l
            JOIN fa.AssetConservation AS d ON d.Id = l.AssetConservationId
            JOIN @Assets AS s ON s.Id = l.AssetId
            JOIN fa.Asset AS a ON a.Id = l.AssetId
            WHERE d.Status = 3 AND d.ValidatedAt > @ValidatedAt AND NOT (@DocumentType = 'FixedAssets.AssetConservation' AND d.Id = @DocumentId)
            ORDER BY a.InventoryNumber);
    IF @Later IS NOT NULL
    BEGIN
        DECLARE @LaterMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Later, N' are o operație sau o amortizare validată după acest document; ',
            N'se stornează numai ultima operație (faceți o operație inversă).'));
        THROW 65490, @LaterMessage, 1;
    END;
END;
