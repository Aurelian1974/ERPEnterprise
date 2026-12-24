CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_Validate
    @CompanyId   int,
    @UserId      int,
    @Id          bigint,
    @RowVersion  binary(8),
    @Number      nvarchar(30)
AS
BEGIN
    -- Validarea iesirii (02.15 M5 2, 3.1), in tranzactia aplicatiei (SP-03; din Vanzari, in tranzactia facturii). Regulile comune: fisele in starile 1-4,
    -- blocate cu UPDLOCK (65601), cu toate componentele active pe document (65110), data iesirii dupa ultima operatie (65602: jurnal intr-o luna de dupa
    -- luna iesirii, loc mutat dupa data ei, intrarea dupa ea); casarea si trecerea in OB cer comisia cu presedinte si aprobarea (65620).
    -- Efecte: cota lunii iesirii (decizia 2 a detalierii M5-M7) = lunile planului curent pana la luna iesirii inca neinregistrate, ca randuri
    -- DEPRECIATION cu sursa iesirea (planul il calculeaza C#, DepreciationPlanService); valorile la iesire pe regim (fa.AssetDisposalLineBook); randul
    -- DISPOSAL care aduce la zero brutul, amortizarea, deprecierea si rezerva (transferata in 1175 de nota); fisa in starea 8 cu data iesirii;
    -- conservarea deschisa se inchide; liniile fiselor din ciornele AML se scot (totalurile refacute). Intoarce liniile cu valorile pe regim, apoi
    -- RowVersion.
    -- Cifrele (SP-29): documentul (Status) 1 ciorna, 3 validat; fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune, 3 conservata, 4 amortizata complet,
    -- 8 iesita; tratamentul lipsei (Treatment) 1 imputata; amortizarea lunii (DepreciationRun.Status) 1 ciorna.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @Kind varchar(12), @Date date, @ApprovedAt datetime2(3);
    SELECT @Status = Status, @Current = RowVersion, @Kind = DisposalKind, @Date = DocumentDate, @ApprovedAt = ApprovedAt
    FROM fa.AssetDisposal WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 65015, N'Ieșirea nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65405, N'Ieșirea nu mai este ciornă; a fost deja validată, stornată sau anulată.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Ieșirea a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    IF @Kind IN ('SCRAP', 'TO_OB')
       AND (NOT EXISTS (SELECT 1 FROM fa.AssetDisposalMember WHERE AssetDisposalId = @Id AND IsChairman = 1) OR @ApprovedAt IS NULL)
        THROW 65620, N'Casarea și trecerea în obiecte de inventar cer comisia, cu președinte, și aprobarea șefului administrativ.', 1;
    -- Lipsa (pasul M5.6): fiecare fisa aleasa (nu componentele adaugate automat) are tratamentul (65630).
    IF @Kind = 'SHORTAGE' AND EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS l
                                      WHERE l.AssetDisposalId = @Id AND l.ParentLineId IS NULL
                                        AND NOT EXISTS (SELECT 1 FROM fa.AssetDisposalCharge AS c WHERE c.AssetDisposalId = @Id AND c.AssetId = l.AssetId))
        THROW 65630, N'Alegeți tratamentul fiecărei fișe lipsă: imputată, neimputabilă sau acoperită de asigurare.', 1;

    DECLARE @Month date = DATEFROMPARTS(YEAR(@Date), MONTH(@Date), 1);
    DECLARE @Assets fa.AssetIdList;
    INSERT INTO @Assets (Id) SELECT AssetId FROM fa.AssetDisposalLine WHERE AssetDisposalId = @Id;

    DECLARE @NotActive nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM fa.Asset AS a WITH (UPDLOCK, HOLDLOCK)
        JOIN @Assets AS s ON s.Id = a.Id
        WHERE a.Status NOT IN (1, 2, 3, 4)
           OR EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS x WHERE x.AssetId = a.Id AND x.IsPosted = 1)
        ORDER BY a.InventoryNumber);
    IF @NotActive IS NOT NULL
    BEGIN
        DECLARE @NotActiveMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @NotActive, N' nu mai poate ieși: este deja ieșită, compusă sau anulată.'));
        THROW 65601, @NotActiveMessage, 1;
    END;

    DECLARE @Component nvarchar(30) = (
        SELECT TOP (1) c.InventoryNumber
        FROM fa.Asset AS c
        JOIN @Assets AS s ON s.Id = c.ParentAssetId
        WHERE c.Status IN (1, 2, 3, 4) AND NOT EXISTS (SELECT 1 FROM @Assets AS x WHERE x.Id = c.Id)
        ORDER BY c.InventoryNumber);
    IF @Component IS NOT NULL
    BEGIN
        DECLARE @ComponentMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Componenta activă ', @Component, N' a unei fișe care iese lipsește din document.'));
        THROW 65110, @ComponentMessage, 1;
    END;

    DECLARE @Later nvarchar(30) = (
        SELECT TOP (1) a.InventoryNumber
        FROM @Assets AS s
        JOIN fa.Asset AS a ON a.Id = s.Id
        WHERE a.IntakeDate > @Date
           OR EXISTS (SELECT 1 FROM fa.AssetLedger AS g WHERE g.AssetId = s.Id AND g.PeriodDate > @Month)
           OR EXISTS (SELECT 1 FROM fa.AssetPlacement AS p WHERE p.AssetId = s.Id AND p.ValidFrom > @Date)
        ORDER BY a.InventoryNumber);
    IF @Later IS NOT NULL
    BEGIN
        DECLARE @LaterMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Later, N' are o operație validată după data ieșirii; ieșirea are loc după ultima operație.'));
        THROW 65602, @LaterMessage, 1;
    END;

    -- Cota lunii iesirii (si lunile ramase inaintea ei): planul curent, ca la generarea AML.
    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, DepreciationDelta, UnitsDelta, MonthsDelta, DocumentType, DocumentId,
        DocumentLineId, CreatedBy)
    SELECT l.AssetId, b.BookCode, s.PeriodMonth, 'DEPRECIATION', s.Amount, ISNULL(s.Units, 0), 1, 'FixedAssets.AssetDisposal', @Id, l.Id, @UserId
    FROM fa.AssetDisposalLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
    JOIN fa.DepreciationSchedule AS s ON s.AssetBookId = b.Id AND s.IsCurrent = 1
    WHERE l.AssetDisposalId = @Id AND a.Status IN (2, 3, 4)
      AND s.PeriodMonth <= @Month AND s.IsSuspended = 0 AND s.Amount > 0
      AND (b.IsSuspended = 0 OR b.SuspendedFrom > s.PeriodMonth)
      AND NOT EXISTS (SELECT 1
                      FROM fa.AssetLedger AS g
                      WHERE g.AssetId = l.AssetId AND g.BookCode = b.BookCode AND g.PeriodDate = s.PeriodMonth AND g.MovementType = 'DEPRECIATION'
                      GROUP BY g.AssetId
                      HAVING SUM(CAST(g.MonthsDelta AS int)) > 0 OR SUM(g.DepreciationDelta) <> 0);

    -- Linia: starea dinainte, grupa, centrul de cost la data iesirii, conservarea deschisa.
    UPDATE l
    SET PriorAssetStatus = a.Status, AssetGroupId = a.AssetGroupId, IsPosted = 1,
        CostCenterId = (SELECT TOP (1) p.CostCenterId FROM fa.AssetPlacement AS p
                        WHERE p.AssetId = l.AssetId AND p.ValidFrom <= @Date AND (p.ValidTo IS NULL OR p.ValidTo >= @Date)
                        ORDER BY p.ValidFrom DESC),
        ConservationLineId = (SELECT TOP (1) c.Id FROM fa.AssetConservationLine AS c WITH (UPDLOCK, HOLDLOCK) WHERE c.AssetId = l.AssetId AND c.IsOpen = 1)
    FROM fa.AssetDisposalLine AS l
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    WHERE l.AssetDisposalId = @Id;

    -- Soldul donatiei sau al plusului la inventar (M7.8) trece la venituri la iesire (4753/4754 = 7584), pe regimul BOOK.
    INSERT INTO fa.AssetDisposalLineBook (AssetDisposalLineId, BookCode, GrossValue, AccumulatedDepreciation, ExitDepreciation, ExitMonths, Impairment,
        RevaluationReserve, GrantRelease)
    SELECT l.Id, v.BookCode, v.GrossValue, v.AccumulatedDepreciation,
           ISNULL(x.Amount, 0), ISNULL(x.Months, 0), v.Impairment, v.RevaluationReserve,
           CASE WHEN v.BookCode = 'BOOK' AND gr.Remaining > 0 THEN gr.Remaining ELSE 0 END
    FROM fa.AssetDisposalLine AS l
    JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId
    LEFT JOIN fa.tvf_AssetGrant(@CompanyId) AS gr ON gr.AssetId = l.AssetId
    OUTER APPLY (SELECT SUM(g.DepreciationDelta) AS Amount, SUM(CAST(g.MonthsDelta AS int)) AS Months
                 FROM fa.AssetLedger AS g
                 WHERE g.DocumentType = 'FixedAssets.AssetDisposal' AND g.DocumentId = @Id AND g.DocumentLineId = l.Id AND g.BookCode = v.BookCode
                   AND g.MovementType = 'DEPRECIATION') AS x
    WHERE l.AssetDisposalId = @Id;

    -- Suma imputata e cel putin valoarea neta BOOK a fisei cu componentele ei (M5 3.4; 65631).
    DECLARE @BelowNet nvarchar(2048) = core.fn_ThrowMessage((
        SELECT TOP (1) CONCAT(N'Suma imputată pentru ', a.InventoryNumber, N' (', FORMAT(c.Amount, 'N2', 'ro-RO'), N') este sub valoarea netă (',
                              FORMAT(n.NetValue, 'N2', 'ro-RO'), N').')
        FROM fa.AssetDisposalCharge AS c
        JOIN fa.Asset AS a ON a.Id = c.AssetId
        JOIN fa.AssetDisposalLine AS l ON l.AssetDisposalId = @Id AND l.AssetId = c.AssetId
        CROSS APPLY (SELECT SUM(k.NetValue) AS NetValue
                     FROM fa.AssetDisposalLine AS x
                     JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = x.Id AND k.BookCode = 'BOOK'
                     WHERE x.AssetDisposalId = @Id AND (x.Id = l.Id OR x.ParentLineId = l.Id)) AS n
        WHERE c.AssetDisposalId = @Id AND c.Treatment = 1 AND c.Amount < n.NetValue));
    IF @BelowNet IS NOT NULL
        THROW 65631, @BelowNet, 1;

    INSERT INTO fa.AssetLedger (AssetId, BookCode, PeriodDate, MovementType, GrossDelta, DepreciationDelta, ImpairmentDelta, ReserveDelta, DocumentType,
        DocumentId, DocumentLineId, CreatedBy)
    SELECT l.AssetId, k.BookCode, @Month, 'DISPOSAL', -k.GrossValue, -k.AccumulatedDepreciation, -k.Impairment, -k.RevaluationReserve,
           'FixedAssets.AssetDisposal', @Id, l.Id, @UserId
    FROM fa.AssetDisposalLine AS l
    JOIN fa.AssetDisposalLineBook AS k ON k.AssetDisposalLineId = l.Id
    WHERE l.AssetDisposalId = @Id
      AND (k.GrossValue <> 0 OR k.AccumulatedDepreciation <> 0 OR k.Impairment <> 0 OR k.RevaluationReserve <> 0);

    UPDATE c
    SET IsOpen = 0
    FROM fa.AssetConservationLine AS c
    JOIN fa.AssetDisposalLine AS l ON l.ConservationLineId = c.Id
    WHERE l.AssetDisposalId = @Id;

    UPDATE a
    SET Status = 8, DisposalDate = @Date, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    FROM fa.Asset AS a
    JOIN @Assets AS s ON s.Id = a.Id;

    -- Ciornele AML nu mai cuprind fisele iesite (cota lunii a scris-o iesirea).
    DECLARE @Runs TABLE (Id bigint NOT NULL PRIMARY KEY);
    INSERT INTO @Runs (Id)
    SELECT DISTINCT r.Id
    FROM fa.DepreciationRun AS r WITH (UPDLOCK, HOLDLOCK)
    JOIN fa.DepreciationRunLine AS rl ON rl.DepreciationRunId = r.Id
    JOIN @Assets AS s ON s.Id = rl.AssetId
    WHERE r.CompanyId = @CompanyId AND r.Status = 1;

    IF EXISTS (SELECT 1 FROM @Runs)
    BEGIN
        DELETE rl FROM fa.DepreciationRunLine AS rl JOIN @Runs AS r ON r.Id = rl.DepreciationRunId JOIN @Assets AS s ON s.Id = rl.AssetId;
        DELETE re FROM fa.DepreciationRunException AS re JOIN @Runs AS r ON r.Id = re.DepreciationRunId JOIN @Assets AS s ON s.Id = re.AssetId;
        UPDATE r
        SET BookAmount = t.Book, TaxAmount = t.Tax, IfrsAmount = t.Ifrs, SurplusAmount = t.Surplus, AssetCount = t.Assets, ModifiedAt = SYSUTCDATETIME(),
            ModifiedBy = @UserId
        FROM fa.DepreciationRun AS r
        JOIN @Runs AS x ON x.Id = r.Id
        CROSS APPLY (SELECT ISNULL(SUM(CASE WHEN l.BookCode = 'BOOK' AND l.LineKind IN ('REGULAR', 'CATCH_UP') THEN l.Amount END), 0) AS Book,
                            ISNULL(SUM(CASE WHEN l.BookCode = 'TAX' AND l.LineKind IN ('REGULAR', 'CATCH_UP') THEN l.Amount END), 0) AS Tax,
                            ISNULL(SUM(CASE WHEN l.BookCode = 'IFRS' AND l.LineKind IN ('REGULAR', 'CATCH_UP') THEN l.Amount END), 0) AS Ifrs,
                            ISNULL(SUM(CASE WHEN l.BookCode = 'BOOK' AND l.LineKind = 'SURPLUS_TRANSFER' THEN l.Amount END), 0) AS Surplus,
                            COUNT(DISTINCT l.AssetId) AS Assets
                     FROM fa.DepreciationRunLine AS l WHERE l.DepreciationRunId = r.Id) AS t;
    END;

    UPDATE fa.AssetDisposal
    SET Number = @Number, Status = 3, ValidatedAt = SYSUTCDATETIME(), ValidatedBy = @UserId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id;

    EXEC fa.usp_AssetDisposal_Effects @Id = @Id;

    SELECT RowVersion FROM fa.AssetDisposal WHERE Id = @Id;
END;
