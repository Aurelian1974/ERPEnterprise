CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Revise
    @CompanyId int,
    @Id        bigint,
    @Reason    nvarchar(500),
    @Header    nvarchar(max),
    @Lines     nvarchar(max),
    @NetAmountRon decimal(19,4),
    @RowVersion binary(8),
    @ActorId   int
AS
BEGIN
    -- Revizia unei comenzi trimise sau confirmate (02.04, A3 3.5, 4.6): pastreaza versiunea veche ca instantaneu (PurchaseOrderRevision, doar adaugare),
    -- pune continutul nou peste comanda (usp_PurchaseOrder_ApplyVersion) si creste Revision. Daca valoarea in lei creste peste valoarea aprobata cu toleranta
    -- firmei (OrderReapprovalTolerancePct) si exista un nivel de aprobare cerut, comanda trece in „De aprobat” (starea veche se pastreaza in
    -- PendingRevisionStatus), nivelurile se recalculeaza, iar revizia se retrimite doar dupa aprobare; altfel revizia e trimisa (SentAt) de handler.
    -- @Header si @Lines ca la usp_PurchaseOrder_ApplyVersion; toate liniile existente trebuie sa apara (o linie se inchide, nu se sterge), cu LineNumber;
    -- liniile noi au LineNumber nou. Alta stare decat Trimisa/Confirmata: 53201; revizie deja in asteptarea aprobarii: 53213; linie cu varianta sau UM schimbate
    -- sau cantitate sub cea preluata in aval: 53205; crestere de valoare la furnizor blocat: 53010; pret manual peste toleranta fara motiv: 53204; suma
    -- livrarilor diferita de cantitate: 53207; motiv lipsa sau date nevalide: 53016; versiune diferita: 53014; comanda lipseste: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @PartnerId int, @Revision smallint, @OldRon decimal(19,4), @Approved decimal(19,4), @Pending tinyint, @Number nvarchar(30), @DocDate date;
    SELECT @Status = [Status], @PartnerId = PartnerId, @Revision = Revision, @OldRon = NetAmountRon, @Approved = ApprovedNetAmountRon, @Pending = PendingRevisionStatus,
           @Number = Number, @DocDate = DocDate
    FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Pending IS NOT NULL
        THROW 53213, N'Comanda are o revizie în așteptarea aprobării.', 1;
    IF @Status NOT IN (3, 6)
        THROW 53201, N'Doar o comandă trimisă sau confirmată se revizuiește; o ciornă sau o comandă aprobată se modifică direct.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.PurchaseOrder WHERE Id = @Id AND RowVersion = @RowVersion)
        THROW 53014, N'Comanda a fost modificată de alt utilizator; reîncărcați datele.', 1;
    IF NULLIF(LTRIM(RTRIM(@Reason)), N'') IS NULL
        THROW 53016, N'Revizia cere un motiv.', 1;

    CREATE TABLE #Lines (
        LineNumber smallint NOT NULL PRIMARY KEY, ItemVariantId int NULL, UomId int NULL, Qty decimal(19,6) NULL, QtyBase decimal(19,6) NULL, UnitPrice decimal(19,6) NULL,
        PriceSource tinyint NULL, ProposedUnitPrice decimal(19,6) NULL, PriceReason nvarchar(500) NULL, VatRateId int NULL, NetAmount decimal(19,4) NULL, Schedules nvarchar(max) NULL);
    INSERT INTO #Lines
    SELECT LineNumber, ItemVariantId, UomId, Qty, QtyBase, UnitPrice, ISNULL(PriceSource, 5), ProposedUnitPrice, NULLIF(LTRIM(RTRIM(PriceReason)), N''), VatRateId, NetAmount, Schedules
    FROM OPENJSON(@Lines) WITH (LineNumber smallint '$.LineNumber', ItemVariantId int '$.ItemVariantId', UomId int '$.UomId', Qty decimal(19,6) '$.Qty',
        QtyBase decimal(19,6) '$.QtyBase', UnitPrice decimal(19,6) '$.UnitPrice', PriceSource tinyint '$.PriceSource', ProposedUnitPrice decimal(19,6) '$.ProposedUnitPrice',
        PriceReason nvarchar(500) '$.PriceReason', VatRateId int '$.VatRateId', NetAmount decimal(19,4) '$.NetAmount', Schedules nvarchar(max) '$.Schedules' AS JSON);

    IF EXISTS (SELECT 1 FROM #Lines WHERE LineNumber IS NULL OR ItemVariantId IS NULL OR UomId IS NULL OR Qty IS NULL OR Qty <= 0 OR QtyBase IS NULL OR QtyBase <= 0
                                       OR UnitPrice IS NULL OR UnitPrice < 0 OR VatRateId IS NULL OR NetAmount IS NULL)
        THROW 53016, N'O linie are variantă, UM, cantitate, preț sau cotă de TVA nevalide.', 1;
    IF EXISTS (SELECT 1 FROM purch.PurchaseOrderLine AS l WHERE l.OrderId = @Id AND NOT EXISTS (SELECT 1 FROM #Lines AS n WHERE n.LineNumber = l.LineNumber))
        THROW 53016, N'Revizia trebuie să conțină toate liniile comenzii; o linie existentă se închide, nu se șterge.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS n WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v WHERE v.Id = n.ItemVariantId AND v.IsActive = 1))
        THROW 53015, N'O linie are o variantă de articol inexistentă sau inactivă.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS n WHERE NOT EXISTS (SELECT 1 FROM core.ItemVariant AS v JOIN core.v_ItemUom AS iu ON iu.ItemId = v.ItemId
                                                          WHERE v.Id = n.ItemVariantId AND iu.UomId = n.UomId))
        THROW 53005, N'O linie are o unitate de măsură care nu face parte din setul articolului.', 1;

    -- Linia preluata in aval isi pastreaza articolul si UM-ul si nu scade sub cantitatea preluata (Nucleu 3.6.4, 53205).
    IF EXISTS (
        SELECT 1 FROM purch.PurchaseOrderLine AS l JOIN #Lines AS n ON n.LineNumber = l.LineNumber
        WHERE l.OrderId = @Id AND EXISTS (SELECT 1 FROM core.DocumentLink AS d WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id AND d.State IN (1, 2))
          AND (n.ItemVariantId <> l.ItemVariantId OR n.UomId <> l.UomId
               OR n.QtyBase < (SELECT ISNULL(MAX(g.Used), 0) FROM (SELECT SUM(d.Qty) AS Used FROM core.DocumentLink AS d
                                                                   WHERE d.SourceDocumentType = 'Purchasing.PurchaseOrder' AND d.SourceLineId = l.Id AND d.State IN (1, 2)
                                                                   GROUP BY d.ConsumptionGroup) AS g)))
        THROW 53205, N'O linie preluată în aval nu își poate schimba articolul sau UM-ul și nu poate scădea sub cantitatea preluată.', 1;

    DECLARE @TolPct decimal(9,4) = ISNULL((SELECT PriceVarianceTolerancePct FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId), 0);
    IF EXISTS (SELECT 1 FROM #Lines WHERE PriceSource = 5 AND ProposedUnitPrice IS NOT NULL AND UnitPrice > ProposedUnitPrice * (1 + @TolPct / 100.0) AND PriceReason IS NULL)
        THROW 53204, N'Prețul introdus manual depășește prețul propus peste toleranță; precizați motivul.', 1;

    CREATE TABLE #Sched (LineNumber smallint NOT NULL, Seq smallint NOT NULL, Qty decimal(19,6) NOT NULL, RequestedDate date NOT NULL);
    INSERT INTO #Sched SELECT l.LineNumber, s.Seq, s.Qty, s.RequestedDate FROM #Lines AS l
        CROSS APPLY OPENJSON(l.Schedules) WITH (Seq smallint '$.Seq', RequestedDate date '$.RequestedDate', Qty decimal(19,6) '$.Qty') AS s;
    IF EXISTS (SELECT 1 FROM #Sched WHERE Qty <= 0 OR RequestedDate < @DocDate)
        THROW 53016, N'O livrare are cantitate sau dată nevalidă.', 1;
    IF EXISTS (SELECT 1 FROM #Lines AS l WHERE l.Qty <> ISNULL((SELECT SUM(s.Qty) FROM #Sched AS s WHERE s.LineNumber = l.LineNumber), 0))
        THROW 53207, N'Suma livrărilor unei linii diferă de cantitatea liniei.', 1;

    IF @NetAmountRon > @OldRon AND EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
        THROW 53010, N'Furnizorul este blocat; comanda nu poate crește.', 1;

    -- Instantaneul versiunii inlocuite: antetul si liniile cu livrarile si confirmarile lor (formatul cerut de usp_PurchaseOrder_ApplyVersion).
    DECLARE @Snapshot nvarchar(max) = (
        SELECT (SELECT o.RequestedDate, o.PaymentTermDays, o.AdvancePct, o.Incoterm, o.IncotermPlace, o.TransportModeCode, o.SupplierEmail, o.[Language], o.NoteToSupplier,
                       o.InternalNote, o.NetAmount, o.VatAmount, o.TotalAmount, o.NetAmountRon
                FROM purch.PurchaseOrder AS o WHERE o.Id = @Id FOR JSON PATH) AS Header,
               (SELECT l.LineNumber, l.ItemVariantId, l.UomId, l.Qty, l.QtyBase, l.UnitPrice, l.DiscountPct, l.PriceSource, l.PriceListLineId, l.ProposedUnitPrice, l.PriceReason,
                       l.VatRateId, l.NetAmount, l.SupplierItemCode, l.CostCenterId, l.ProjectId, l.ConfirmedUnitPrice, l.ConfirmationState,
                       (SELECT s.Seq, s.RequestedDate, s.Qty, s.ConfirmedDate, s.ConfirmedQty FROM purch.PurchaseOrderSchedule AS s WHERE s.LineId = l.Id ORDER BY s.Seq
                        FOR JSON PATH) AS Schedules
                FROM purch.PurchaseOrderLine AS l WHERE l.OrderId = @Id ORDER BY l.LineNumber FOR JSON PATH) AS Lines
        FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);

    EXEC purch.usp_PurchaseOrder_ApplyVersion @OrderId = @Id, @Header = @Header, @Lines = @Lines, @Explicit = 0, @ActorId = @ActorId;

    -- Reaprobare: crestere a valorii in lei peste cea aprobata cu toleranta firmei si cel putin un nivel cerut de reguli (A3 4.6).
    DECLARE @Tol decimal(9,4) = ISNULL((SELECT OrderReapprovalTolerancePct FROM purch.PurchaseSettings WHERE CompanyId = @CompanyId), 0);
    DECLARE @Net decimal(19,4) = (SELECT NetAmount FROM purch.PurchaseOrder WHERE Id = @Id);
    DECLARE @CostCenter int = (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END FROM purch.PurchaseOrderLine WHERE OrderId = @Id);
    DECLARE @MaxLineRon decimal(19,4) = (SELECT MAX(NetAmount) FROM purch.PurchaseOrderLine WHERE OrderId = @Id) * CASE WHEN @Net = 0 THEN 1 ELSE @NetAmountRon / @Net END;
    DECLARE @Required tinyint = ISNULL((SELECT MAX(s.[Level]) FROM purch.fn_ApprovalSteps(@CompanyId, 'PurchaseOrder', @CostCenter) AS s
                                        WHERE (s.Basis = 1 AND s.ThresholdRon <= @NetAmountRon) OR (s.Basis = 2 AND s.ThresholdRon <= @MaxLineRon)), 0);
    DECLARE @NeedsApproval bit = CASE WHEN @NetAmountRon > ISNULL(@Approved, @OldRon) * (1 + @Tol / 100.0) AND @Required > 0 THEN 1 ELSE 0 END;

    INSERT INTO purch.PurchaseOrderRevision (OrderId, Revision, ChangedBy, Reason, SnapshotJson, NetAmountRonBefore, NetAmountRonAfter, RequiredReapproval, SentAt)
    VALUES (@Id, @Revision, @ActorId, LTRIM(RTRIM(@Reason)), @Snapshot, @OldRon, @NetAmountRon, @NeedsApproval, CASE WHEN @NeedsApproval = 1 THEN NULL ELSE SYSUTCDATETIME() END);

    UPDATE purch.PurchaseOrder
    SET Revision = @Revision + 1,
        [Status] = CASE WHEN @NeedsApproval = 1 THEN 2 ELSE [Status] END,
        PendingRevisionStatus = CASE WHEN @NeedsApproval = 1 THEN @Status END,
        RequiredLevel = CASE WHEN @NeedsApproval = 1 THEN @Required ELSE RequiredLevel END,
        CurrentLevel = CASE WHEN @NeedsApproval = 1 THEN 1 ELSE CurrentLevel END,
        SubmittedAt = CASE WHEN @NeedsApproval = 1 THEN SYSUTCDATETIME() ELSE SubmittedAt END,
        SubmittedBy = CASE WHEN @NeedsApproval = 1 THEN @ActorId ELSE SubmittedBy END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;

    IF @NeedsApproval = 1
        EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
            @FromStatus = @Status, @ToStatus = 2, @Reason = N'Revizie cu valoare crescută: reaprobare', @UserId = @ActorId;

    EXEC purch.usp_PurchaseOrder_RefreshState @CompanyId = @CompanyId, @Id = @Id, @ActorId = @ActorId, @Return = 0;

    SELECT Id, Number, [Status], Revision, PartnerId, CAST(@NeedsApproval AS bit) AS NeedsApproval, @OldRon AS NetAmountRonBefore, NetAmountRon AS NetAmountRonAfter, RowVersion
    FROM purch.PurchaseOrder WHERE Id = @Id;
END;
