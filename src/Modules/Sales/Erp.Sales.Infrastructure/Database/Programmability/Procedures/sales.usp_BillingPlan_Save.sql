CREATE OR ALTER PROCEDURE sales.usp_BillingPlan_Save
    @CompanyId  int,
    @Header     nvarchar(max),
    @Lines      nvarchar(max),
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Planul de facturare (02.03, V5 3.6): antetul si liniile (dupa Id: cele noi se adauga, cele date se actualizeaza, cele scoase se sterg sau, daca au
    -- fost deja facturate, se incheie la ultima perioada facturata). Doar articole nestocabile sau servicii (52541); UM-ul liniei de articol, implicit cel de
    -- baza. Indexarea dupa curs (3) tine valuta; schimbarea ei sterge cursul de referinta. Planul incheiat nu se modifica. Lipsa (52020); versiune diferita (52017). Intoarce Id-ul si versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Id bigint = JSON_VALUE(@Header, '$.Id');
    BEGIN TRANSACTION;

    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.BillingPlan WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Planul de facturare nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Planul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        IF @Status = 4
            THROW 52020, N'Planul încheiat nu se mai modifică.', 1;
    END;

    DECLARE @L TABLE (Seq int IDENTITY(1,1), Id bigint NULL, ItemVariantId int NULL, LineText nvarchar(300) NULL, UomId int NULL, Qty decimal(19,6),
        UnitPrice decimal(19,6), VatRateId int, ValidFrom date NULL, ValidTo date NULL, CostCenterId int NULL, ProjectId int NULL);
    INSERT INTO @L (Id, ItemVariantId, LineText, UomId, Qty, UnitPrice, VatRateId, ValidFrom, ValidTo, CostCenterId, ProjectId)
    SELECT j.Id, j.ItemVariantId, j.LineText, j.UomId, j.Qty, j.UnitPrice, j.VatRateId, j.ValidFrom, j.ValidTo, j.CostCenterId, j.ProjectId
    FROM OPENJSON(@Lines) WITH (Id bigint, ItemVariantId int, LineText nvarchar(300), UomId int, Qty decimal(19,6), UnitPrice decimal(19,6), VatRateId int,
        ValidFrom date, ValidTo date, CostCenterId int, ProjectId int) AS j;

    IF EXISTS (SELECT 1 FROM @L AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId JOIN core.Item AS i ON i.Id = v.ItemId WHERE i.IsStockable = 1)
        THROW 52541, N'Planul de facturare are doar servicii și articole nestocabile.', 1;
    UPDATE l SET UomId = i.BaseUomId
    FROM @L AS l JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId JOIN core.Item AS i ON i.Id = v.ItemId
    WHERE l.UomId IS NULL;
    IF EXISTS (SELECT 1 FROM @L WHERE UomId IS NULL)
        THROW 52020, N'Linia de serviciu a planului nu are unitatea de măsură.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF EXISTS (SELECT 1 FROM OPENJSON(@Header) WITH (CostCenterId int, ProjectId int) AS l CROSS APPLY (VALUES (l.CostCenterId, 'COST_CENTER'), (l.ProjectId, 'PROJECT')) AS x (Id, DimensionType)
               WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                   WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
       OR EXISTS (SELECT 1 FROM @L AS l CROSS APPLY (VALUES (l.CostCenterId, 'COST_CENTER'), (l.ProjectId, 'PROJECT')) AS x (Id, DimensionType)
               WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                   WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
        THROW 52018, N'Un centru de cost sau un proiect al planului nu există în firmă.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO sales.BillingPlan (CompanyId, PartnerId, ContractRef, CurrencyCode, Frequency, IntervalCount, BillingDay, BillingMode, StartDate, EndDate,
            Indexation, IndexationPct, IndexationCurrency, AutoValidate, PaymentTermDays, PaymentMethodId, CostCenterId, ProjectId, Notes, CreatedBy)
        SELECT @CompanyId, h.PartnerId, h.ContractRef, h.CurrencyCode, h.Frequency, h.IntervalCount, h.BillingDay, h.BillingMode, h.StartDate, h.EndDate,
            h.Indexation, h.IndexationPct, CASE WHEN h.Indexation = 3 THEN h.IndexationCurrency END, h.AutoValidate, h.PaymentTermDays, h.PaymentMethodId,
            h.CostCenterId, h.ProjectId, h.Notes, @UserId
        FROM OPENJSON(@Header) WITH (PartnerId int, ContractRef nvarchar(50), CurrencyCode char(3), Frequency tinyint, IntervalCount tinyint, BillingDay tinyint,
            BillingMode tinyint, StartDate date, EndDate date, Indexation tinyint, IndexationPct decimal(9,4), IndexationCurrency char(3), AutoValidate bit, PaymentTermDays smallint,
            PaymentMethodId int, CostCenterId int, ProjectId int, Notes nvarchar(500)) AS h;
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE b SET PartnerId = h.PartnerId, ContractRef = h.ContractRef, CurrencyCode = h.CurrencyCode, Frequency = h.Frequency,
            IntervalCount = h.IntervalCount, BillingDay = h.BillingDay, BillingMode = h.BillingMode, StartDate = h.StartDate, EndDate = h.EndDate,
            Indexation = h.Indexation, IndexationPct = h.IndexationPct, IndexationCurrency = CASE WHEN h.Indexation = 3 THEN h.IndexationCurrency END,
            IndexationBaseRate = CASE WHEN h.Indexation = 3 AND b.IndexationCurrency = h.IndexationCurrency THEN b.IndexationBaseRate END,
            AutoValidate = h.AutoValidate, PaymentTermDays = h.PaymentTermDays,
            PaymentMethodId = h.PaymentMethodId, CostCenterId = h.CostCenterId, ProjectId = h.ProjectId, Notes = h.Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        FROM sales.BillingPlan AS b
        CROSS JOIN OPENJSON(@Header) WITH (PartnerId int, ContractRef nvarchar(50), CurrencyCode char(3), Frequency tinyint, IntervalCount tinyint,
            BillingDay tinyint, BillingMode tinyint, StartDate date, EndDate date, Indexation tinyint, IndexationPct decimal(9,4), IndexationCurrency char(3), AutoValidate bit,
            PaymentTermDays smallint, PaymentMethodId int, CostCenterId int, ProjectId int, Notes nvarchar(500)) AS h
        WHERE b.Id = @Id;
    END;

    IF EXISTS (SELECT 1 FROM @L WHERE Id IS NOT NULL AND Id NOT IN (SELECT Id FROM sales.BillingPlanLine WHERE PlanId = @Id))
        THROW 52020, N'Linia planului nu există.', 1;

    -- Numerotarea se reface: intai numere temporare negative, ca sa nu se ciocneasca cu UQ_BPL.
    UPDATE sales.BillingPlanLine SET [LineNo] = -[LineNo] WHERE PlanId = @Id;

    DELETE pl FROM sales.BillingPlanLine AS pl
    WHERE pl.PlanId = @Id AND pl.Id NOT IN (SELECT Id FROM @L WHERE Id IS NOT NULL)
      AND NOT EXISTS (SELECT 1 FROM sales.SalesInvoiceLine AS il WHERE il.BillingPlanLineId = pl.Id);

    UPDATE pl SET [LineNo] = l.Seq, ItemVariantId = l.ItemVariantId, LineText = l.LineText, UomId = l.UomId, Qty = l.Qty, UnitPrice = l.UnitPrice,
        VatRateId = l.VatRateId, ValidFrom = l.ValidFrom, ValidTo = l.ValidTo, CostCenterId = l.CostCenterId, ProjectId = l.ProjectId
    FROM sales.BillingPlanLine AS pl JOIN @L AS l ON l.Id = pl.Id
    WHERE pl.PlanId = @Id;

    INSERT INTO sales.BillingPlanLine (PlanId, [LineNo], ItemVariantId, LineText, UomId, Qty, UnitPrice, VatRateId, ValidFrom, ValidTo, CostCenterId, ProjectId)
    SELECT @Id, l.Seq, l.ItemVariantId, l.LineText, l.UomId, l.Qty, l.UnitPrice, l.VatRateId, l.ValidFrom, l.ValidTo, l.CostCenterId, l.ProjectId
    FROM @L AS l WHERE l.Id IS NULL;

    -- Liniile scoase dar deja facturate se incheie la ultima perioada facturata si trec la sfarsitul listei.
    DECLARE @Last date = (SELECT ISNULL(LastBilledPeriodEnd, DATEADD(DAY, -1, StartDate)) FROM sales.BillingPlan WHERE Id = @Id);
    DECLARE @Max smallint = ISNULL((SELECT MAX(Seq) FROM @L), 0);
    WITH Ended AS (SELECT pl.*, ROW_NUMBER() OVER (ORDER BY pl.[LineNo] DESC) AS n FROM sales.BillingPlanLine AS pl WHERE pl.PlanId = @Id AND pl.[LineNo] < 0)
    UPDATE Ended SET [LineNo] = @Max + n, ValidTo = CASE WHEN ValidTo IS NULL OR ValidTo > @Last THEN @Last ELSE ValidTo END,
        ValidFrom = CASE WHEN ValidFrom > @Last THEN @Last ELSE ValidFrom END;

    COMMIT;
    SELECT Id, RowVersion FROM sales.BillingPlan WHERE Id = @Id;
END;
