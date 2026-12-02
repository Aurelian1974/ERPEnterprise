CREATE OR ALTER PROCEDURE purch.usp_ReceiptReport_Save
    @CompanyId  int,
    @ReceiptId  bigint,
    @ReportDate date,
    @Conclusion nvarchar(2000) = NULL,
    @Members    nvarchar(max),
    @ActorId    int
AS
BEGIN
    -- Creeaza sau inlocuieste procesul-verbal al unui NIR in ciorna (02.04, A4 3.4, 4.5 pasul 3). @Members = tablou JSON {UserId, ExternalName, ExternalDocument,
    -- ExternalCapacity, Role, Signed}; rolurile 1 presedinte si 2 membru au UserId, 3 extern are nume. NIR lipsa: 53017; NIR care nu e in ciorna: 53301; membri
    -- nevalizi sau dubluri: 53016. Numarul din seria PVR se aloca la validarea NIR-ului (usp_ReceiptReport_SetNumber). Intoarce versiunea.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint = (SELECT [Status] FROM purch.GoodsReceipt WITH (UPDLOCK, HOLDLOCK) WHERE Id = @ReceiptId AND CompanyId = @CompanyId);
    IF @Status IS NULL
        THROW 53017, N'NIR-ul nu există.', 1;
    IF @Status <> 1
        THROW 53301, N'Procesul-verbal se completează doar pe un NIR în ciornă.', 1;

    SET @Conclusion = NULLIF(LTRIM(RTRIM(@Conclusion)), N'');
    CREATE TABLE #M (UserId int NULL, ExternalName nvarchar(150) NULL, ExternalDocument nvarchar(100) NULL, ExternalCapacity nvarchar(100) NULL, [Role] tinyint NOT NULL, Signed bit NOT NULL);
    INSERT INTO #M
    SELECT UserId, NULLIF(LTRIM(RTRIM(ExternalName)), N''), NULLIF(LTRIM(RTRIM(ExternalDocument)), N''), NULLIF(LTRIM(RTRIM(ExternalCapacity)), N''), [Role], ISNULL(Signed, 0)
    FROM OPENJSON(ISNULL(@Members, N'[]')) WITH (UserId int '$.UserId', ExternalName nvarchar(150) '$.ExternalName', ExternalDocument nvarchar(100) '$.ExternalDocument',
        ExternalCapacity nvarchar(100) '$.ExternalCapacity', [Role] tinyint '$.Role', Signed bit '$.Signed');
    IF EXISTS (SELECT 1 FROM #M WHERE ([Role] = 3 AND (UserId IS NOT NULL OR ExternalName IS NULL)) OR ([Role] IN (1, 2) AND UserId IS NULL) OR [Role] NOT IN (1, 2, 3))
       OR EXISTS (SELECT UserId FROM #M WHERE UserId IS NOT NULL GROUP BY UserId HAVING COUNT(*) > 1)
       OR (SELECT COUNT(*) FROM #M WHERE [Role] = 1) > 1
        THROW 53016, N'Membrii procesului-verbal nu sunt valizi: utilizatori fără dubluri, cel mult un președinte, delegații externi cu nume.', 1;

    DECLARE @ReportId bigint = (SELECT Id FROM purch.ReceiptReport WHERE ReceiptId = @ReceiptId);
    IF @ReportId IS NULL
    BEGIN
        INSERT INTO purch.ReceiptReport (CompanyId, ReceiptId, ReportDate, Conclusion, CreatedBy) VALUES (@CompanyId, @ReceiptId, @ReportDate, @Conclusion, @ActorId);
        SET @ReportId = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE purch.ReceiptReport SET ReportDate = @ReportDate, Conclusion = @Conclusion, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @ReportId;
        DELETE FROM purch.ReceiptReportMember WHERE ReportId = @ReportId;
    END;

    INSERT INTO purch.ReceiptReportMember (ReportId, UserId, ExternalName, ExternalDocument, ExternalCapacity, [Role], Signed)
    SELECT @ReportId, UserId, ExternalName, ExternalDocument, ExternalCapacity, [Role], Signed FROM #M;

    SELECT RowVersion FROM purch.ReceiptReport WHERE Id = @ReportId;
END;
