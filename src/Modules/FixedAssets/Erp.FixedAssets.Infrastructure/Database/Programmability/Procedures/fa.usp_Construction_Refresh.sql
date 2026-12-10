CREATE OR ALTER PROCEDURE fa.usp_Construction_Refresh
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Totalurile si starea investitiei in curs (02.15 M2 3.5, pasul M2.5a), in tranzactia apelantului: acumulatul = costurile active, decontatul = liniile intrarilor
    -- MFI-INC validate (Status 2) cu sursa investitia. Starea: 1 activa (nimic decontat), 2 decontata partial, 3 decontata (tot acumulatul); 9 anulata ramane.
    -- CK_ConstructionInProgress_Amounts refuza un decontat peste acumulat (65106 il ridica apelantii inainte). Dobanda doar IFRS (M2.5b) nu intra in acumulat:
    -- IfrsOnlyAmount = dobanda doar IFRS activa, IfrsOnlySettled = partea ei din liniile intrarilor validate (IfrsExtraValue).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Accumulated decimal(19,2) = (SELECT ISNULL(SUM(Amount), 0) FROM fa.ConstructionCost WHERE ConstructionId = @Id AND Status = 2 AND IfrsOnly = 0);
    DECLARE @IfrsOnly decimal(19,2) = (SELECT ISNULL(SUM(Amount), 0) FROM fa.ConstructionCost WHERE ConstructionId = @Id AND Status = 2 AND IfrsOnly = 1);
    DECLARE @Settled decimal(19,2) = (
        SELECT ISNULL(SUM(l.IntakeValue + l.NonDeductibleVat + l.AdditionalCost), 0)
        FROM fa.AssetIntakeLine AS l
        JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
        WHERE i.CompanyId = @CompanyId AND i.Status = 2 AND l.SourceDocumentType = 'FixedAssets.ConstructionInProgress' AND l.SourceDocumentId = @Id);
    DECLARE @IfrsSettled decimal(19,2) = (
        SELECT ISNULL(SUM(l.IfrsExtraValue), 0)
        FROM fa.AssetIntakeLine AS l
        JOIN fa.AssetIntake AS i ON i.Id = l.AssetIntakeId
        WHERE i.CompanyId = @CompanyId AND i.Status = 2 AND l.SourceDocumentType = 'FixedAssets.ConstructionInProgress' AND l.SourceDocumentId = @Id);

    IF @Settled > @Accumulated OR @IfrsSettled > @IfrsOnly
        THROW 65106, N'Decontarea depășește valoarea acumulată a investiției.', 1;

    UPDATE fa.ConstructionInProgress
    SET AccumulatedAmount = @Accumulated, SettledAmount = @Settled, IfrsOnlyAmount = @IfrsOnly, IfrsOnlySettled = @IfrsSettled,
        Status = CASE WHEN Status = 9 THEN 9 WHEN @Settled = 0 THEN 1 WHEN @Settled >= @Accumulated THEN 3 ELSE 2 END
    WHERE Id = @Id AND CompanyId = @CompanyId;
END;
