CREATE OR ALTER PROCEDURE sales.usp_ConsignmentReport_Save
    @CompanyId              int,
    @Id                     bigint = NULL,
    @DocDate                date,
    @PartnerId              int,
    @ConsignmentWarehouseId int,
    @PeriodFrom             date,
    @PeriodTo               date,
    @Source                 tinyint,
    @Note                   nvarchar(500) = NULL,
    @Lines                  nvarchar(max),
    @RowVersion             binary(8) = NULL,
    @UserId                 int
AS
BEGIN
    -- Ciorna raportului de consum (02.03, V4 3.10): clientul, gestiunea lui de consignatie (verificata de aplicatie, 52361), perioada si cantitatile
    -- vandute in UM de baza (@Lines: [{ItemVariantId, QtyBase}], o linie pe varianta). Raportul validat nu se mai modifica (52359). Lipsa (52020);
    -- versiune (52017); date invalide (52019). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @PeriodTo < @PeriodFrom OR @Source NOT IN (1, 2)
       OR EXISTS (SELECT 1 FROM OPENJSON(@Lines) WITH (QtyBase decimal(19,6)) WHERE ISNULL(QtyBase, 0) <= 0)
       OR EXISTS (SELECT ItemVariantId FROM OPENJSON(@Lines) WITH (ItemVariantId int) GROUP BY ItemVariantId HAVING COUNT(*) > 1)
        THROW 52019, N'Raportul de consum are perioada validă și câte o linie pe articol, cu cantitate pozitivă.', 1;

    BEGIN TRANSACTION;
    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Status tinyint, @Current binary(8);
        SELECT @Status = [Status], @Current = RowVersion FROM sales.ConsignmentReport WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
        IF @Status IS NULL
            THROW 52020, N'Raportul de consum nu există în firmă.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52017, N'Raportul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        IF @Status <> 1
            THROW 52359, N'Raportul validat nu se mai modifică.', 1;
        UPDATE sales.ConsignmentReport SET DocDate = @DocDate, PartnerId = @PartnerId, ConsignmentWarehouseId = @ConsignmentWarehouseId,
            PeriodFrom = @PeriodFrom, PeriodTo = @PeriodTo, Source = @Source, Note = @Note, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM sales.ConsignmentReportLine WHERE ReportId = @Id;
    END
    ELSE
    BEGIN
        INSERT INTO sales.ConsignmentReport (CompanyId, DocDate, PartnerId, ConsignmentWarehouseId, PeriodFrom, PeriodTo, Source, Note, CreatedBy)
        VALUES (@CompanyId, @DocDate, @PartnerId, @ConsignmentWarehouseId, @PeriodFrom, @PeriodTo, @Source, @Note, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END;

    INSERT INTO sales.ConsignmentReportLine (ReportId, [LineNo], ItemVariantId, QtyBase)
    SELECT @Id, ROW_NUMBER() OVER (ORDER BY CAST(a.[key] AS int)), j.ItemVariantId, j.QtyBase
    FROM OPENJSON(@Lines) AS a CROSS APPLY OPENJSON(a.[value]) WITH (ItemVariantId int, QtyBase decimal(19,6)) AS j;
    COMMIT;
    SELECT Id, RowVersion FROM sales.ConsignmentReport WHERE Id = @Id;
END;
