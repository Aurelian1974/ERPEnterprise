CREATE OR ALTER PROCEDURE fin.usp_RecurringEntryTemplate_Save
    @Id           int = NULL,
    @CompanyId    int,
    @Name         nvarchar(200),
    @JournalId    int,
    @Periodicity  tinyint,
    @NextDate     date,
    @EndDate      date = NULL,
    @Description  nvarchar(400) = NULL,
    @Lines        nvarchar(max),
    @RowVersion   binary(8) = NULL,
    @UserId       int
AS
BEGIN
    -- Sablonul unei note recurente (C2 3.8): jurnalul al instalarii sau al firmei (51021), RowVersion la modificare (51842). Dimensiunile si angajatul
    -- liniilor (JSON RecurringLines) sunt ale firmei (51021): altfel ciorna s-ar refuza abia la generarea din job (fin.usp_JournalEntry_SaveDraft).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM fin.Journal WHERE Id = @JournalId AND IsActive = 1 AND (CompanyId IS NULL OR CompanyId = @CompanyId))
        THROW 51021, N'Jurnalul nu există.', 1;
    -- Referintele sunt ale firmei curente (SP-25; R115).
    IF EXISTS (SELECT 1 FROM OPENJSON(@Lines) WITH (EmployeeId int '$.employeeId') AS l
               WHERE l.EmployeeId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.Employee AS e WHERE e.Id = l.EmployeeId AND e.CompanyId = @CompanyId))
        THROW 51021, N'Angajatul unei linii nu aparține firmei.', 1;
    IF EXISTS (SELECT 1
               FROM OPENJSON(@Lines) WITH (CostCenterId int '$.costCenterId', ProjectId int '$.projectId', WarehouseId int '$.warehouseId',
                   SiteId int '$.siteId') AS l
               CROSS APPLY (VALUES (l.CostCenterId, 'COST_CENTER'), (l.ProjectId, 'PROJECT'), (l.WarehouseId, 'WAREHOUSE'), (l.SiteId, 'SITE'))
                   AS x (Id, DimensionType)
               WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                   WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
        THROW 51021, N'O dimensiune a unei linii (centru de cost, proiect, gestiune sau șantier) nu există în firmă.', 1;

    IF @Id IS NULL
    BEGIN
        INSERT INTO fin.RecurringEntryTemplate (CompanyId, Name, JournalId, Periodicity, NextDate, EndDate, Description, Lines, CreatedBy)
        VALUES (@CompanyId, @Name, @JournalId, @Periodicity, @NextDate, @EndDate, @Description, @Lines, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE fin.RecurringEntryTemplate
        SET Name = @Name, JournalId = @JournalId, Periodicity = @Periodicity, NextDate = @NextDate, EndDate = @EndDate, Description = @Description,
            Lines = @Lines, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 51842, N'Șablonul a fost modificat între timp sau nu există.', 1;
    END;

    SELECT Id, RowVersion FROM fin.RecurringEntryTemplate WHERE Id = @Id;
END;
