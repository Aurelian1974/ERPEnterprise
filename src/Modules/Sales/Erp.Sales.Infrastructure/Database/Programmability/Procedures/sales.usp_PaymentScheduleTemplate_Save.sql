CREATE OR ALTER PROCEDURE sales.usp_PaymentScheduleTemplate_Save
    @CompanyId  int,
    @Id         int = NULL,
    @Code       nvarchar(20),
    @Name       nvarchar(100),
    @IsActive   bit,
    @Lines      nvarchar(max),
    @RowVersion binary(8) = NULL,
    @UserId     int
AS
BEGIN
    -- Sablonul de scadente al firmei (02.03 V5 3.8): transele (procent > 0, zile 0–730 distincte) insumeaza 100 % (52570). Sabloanele livrate
    -- nu se modifica (52573); codul e unic printre sabloanele vazute de firma (52572); lipsa (52571); versiune (52574). Intoarce Id si RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @L TABLE (Seq tinyint NOT NULL PRIMARY KEY, Pct decimal(9,4) NOT NULL, DaysAfter smallint NOT NULL);
    INSERT INTO @L (Seq, Pct, DaysAfter)
    SELECT ROW_NUMBER() OVER (ORDER BY j.DaysAfter, j.[key]), j.Pct, j.DaysAfter
    FROM (SELECT CAST([key] AS int) AS [key], CAST(JSON_VALUE([value], '$.pct') AS decimal(9,4)) AS Pct,
                 CAST(JSON_VALUE([value], '$.daysAfter') AS smallint) AS DaysAfter
          FROM OPENJSON(@Lines)) AS j;

    IF NULLIF(LTRIM(RTRIM(@Code)), N'') IS NULL OR NULLIF(LTRIM(RTRIM(@Name)), N'') IS NULL OR NOT EXISTS (SELECT 1 FROM @L)
       OR EXISTS (SELECT 1 FROM @L WHERE Pct <= 0 OR DaysAfter < 0 OR DaysAfter > 730)
       OR (SELECT SUM(Pct) FROM @L) <> 100
       OR EXISTS (SELECT DaysAfter FROM @L GROUP BY DaysAfter HAVING COUNT(*) > 1)
        THROW 52570, N'Șablonul nu e valid: codul, denumirea și tranșele (procente pozitive cu suma 100 %%, zile distincte între 0 și 730).', 1;

    BEGIN TRANSACTION;
    IF @Id IS NOT NULL
    BEGIN
        DECLARE @Owner int, @Current binary(8), @Found bit = 0;
        SELECT @Owner = CompanyId, @Current = RowVersion, @Found = 1 FROM sales.PaymentScheduleTemplate WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id;
        IF @Found = 0 OR (@Owner IS NOT NULL AND @Owner <> @CompanyId)
            THROW 52571, N'Șablonul de scadențe nu există.', 1;
        IF @Owner IS NULL
            THROW 52573, N'Șabloanele livrate nu se modifică; adăugați un șablon propriu.', 1;
        IF @RowVersion IS NULL OR @Current <> @RowVersion
            THROW 52574, N'Șablonul a fost schimbat de alt utilizator; reîncărcați datele.', 1;
        IF EXISTS (SELECT 1 FROM sales.PaymentScheduleTemplate WHERE Id <> @Id AND (CompanyId = @CompanyId OR CompanyId IS NULL) AND CodeKey = UPPER(@Code))
            THROW 52572, N'Există deja un șablon de scadențe cu acest cod.', 1;
        UPDATE sales.PaymentScheduleTemplate SET Code = @Code, Name = @Name, IsActive = @IsActive, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id;
        DELETE FROM sales.PaymentScheduleTemplateLine WHERE TemplateId = @Id;
    END
    ELSE
    BEGIN
        IF EXISTS (SELECT 1 FROM sales.PaymentScheduleTemplate WHERE (CompanyId = @CompanyId OR CompanyId IS NULL) AND CodeKey = UPPER(@Code))
            THROW 52572, N'Există deja un șablon de scadențe cu acest cod.', 1;
        INSERT INTO sales.PaymentScheduleTemplate (CompanyId, Code, Name, IsActive, CreatedBy) VALUES (@CompanyId, @Code, @Name, @IsActive, @UserId);
        SET @Id = SCOPE_IDENTITY();
    END;
    INSERT INTO sales.PaymentScheduleTemplateLine (TemplateId, Seq, Pct, DaysAfter) SELECT @Id, Seq, Pct, DaysAfter FROM @L;
    COMMIT;
    SELECT Id, RowVersion FROM sales.PaymentScheduleTemplate WHERE Id = @Id;
END;
