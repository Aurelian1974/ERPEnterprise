CREATE OR ALTER PROCEDURE sales.usp_ETransport_Upsert
    @CompanyId         int,
    @DeliveryNoteId    bigint,
    @Status            tinyint,
    @RuleId            int = NULL,
    @OperationTypeCode varchar(3) = NULL,
    @PurposeCode       varchar(4) = NULL,
    @RequestId         uniqueidentifier = NULL,
    @VehicleNo         nvarchar(15) = NULL,
    @TrailerNo         nvarchar(15) = NULL,
    @TransportDate     date = NULL,
    @GrossWeightKg     decimal(19,3) = 0,
    @ValueRon          decimal(19,4) = 0,
    @UserId            int
AS
BEGIN
    -- Declaratia e-Transport a avizului (02.03, V4 3.7) si starea ei pe aviz. @Status 0 = nu e cazul: declaratia deschisa (necesara sau respinsa, fara UIT)
    -- se sterge. Altfel se actualizeaza declaratia deschisa (1 necesara, 2 ceruta, 4 respinsa) sau, dupa una obtinuta, anulata sau inchisa, se adauga una
    -- noua (Seq urmator; de exemplu UIT expirat, 52357). 5 Anulata pastreaza UIT-ul (istoric). Intoarce Id (sau NULL) si starea avizului.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;

    IF NOT EXISTS (SELECT 1 FROM sales.SalesDeliveryNote WITH (UPDLOCK, HOLDLOCK) WHERE Id = @DeliveryNoteId AND CompanyId = @CompanyId)
        THROW 52020, N'Avizul nu există în firmă.', 1;

    DECLARE @DeclId bigint, @DeclStatus tinyint;
    SELECT TOP (1) @DeclId = Id, @DeclStatus = [Status] FROM sales.ETransportDeclaration WITH (UPDLOCK)
    WHERE DeliveryNoteId = @DeliveryNoteId ORDER BY Seq DESC;

    IF @Status = 0
    BEGIN
        IF @DeclId IS NOT NULL AND @DeclStatus IN (1, 4)
        BEGIN
            DELETE FROM sales.ETransportDeclaration WHERE Id = @DeclId;
            SET @DeclId = NULL;
        END;
        UPDATE sales.SalesDeliveryNote SET ETransportStatus = CASE WHEN @DeclStatus IN (2, 3) THEN ETransportStatus ELSE 0 END WHERE Id = @DeliveryNoteId;
    END
    ELSE IF @Status = 5
    BEGIN
        UPDATE sales.ETransportDeclaration SET [Status] = 5, RequestId = ISNULL(@RequestId, RequestId), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @DeclId;
        UPDATE sales.SalesDeliveryNote SET ETransportStatus = 5 WHERE Id = @DeliveryNoteId;
    END
    ELSE
    BEGIN
        IF @DeclId IS NULL OR @DeclStatus IN (3, 5, 6)
        BEGIN
            INSERT INTO sales.ETransportDeclaration (CompanyId, DeliveryNoteId, Seq, RuleId, OperationTypeCode, PurposeCode, [Status], RequestId, VehicleNo,
                TrailerNo, TransportDate, GrossWeightKg, ValueRon, SubmittedAt, CreatedBy)
            VALUES (@CompanyId, @DeliveryNoteId,
                ISNULL((SELECT MAX(Seq) FROM sales.ETransportDeclaration WHERE DeliveryNoteId = @DeliveryNoteId), 0) + 1, @RuleId, @OperationTypeCode,
                @PurposeCode, @Status, @RequestId, @VehicleNo, @TrailerNo, @TransportDate, @GrossWeightKg, @ValueRon,
                CASE WHEN @Status = 2 THEN SYSUTCDATETIME() END, @UserId);
            SET @DeclId = SCOPE_IDENTITY();
        END
        ELSE
            UPDATE sales.ETransportDeclaration
            SET RuleId = ISNULL(@RuleId, RuleId), OperationTypeCode = ISNULL(@OperationTypeCode, OperationTypeCode), PurposeCode = ISNULL(@PurposeCode, PurposeCode),
                [Status] = @Status, RequestId = ISNULL(@RequestId, RequestId), VehicleNo = @VehicleNo, TrailerNo = @TrailerNo,
                TransportDate = ISNULL(@TransportDate, TransportDate), GrossWeightKg = @GrossWeightKg, ValueRon = @ValueRon,
                Errors = CASE WHEN @Status = 2 THEN NULL ELSE Errors END, SubmittedAt = CASE WHEN @Status = 2 THEN SYSUTCDATETIME() ELSE SubmittedAt END,
                ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
            WHERE Id = @DeclId;
        UPDATE sales.SalesDeliveryNote SET ETransportStatus = @Status, Uit = CASE WHEN @Status IN (1, 2) THEN NULL ELSE Uit END,
            UitValidUntil = CASE WHEN @Status IN (1, 2) THEN NULL ELSE UitValidUntil END
        WHERE Id = @DeliveryNoteId;
    END;

    COMMIT;
    SELECT @DeclId AS Id, ETransportStatus FROM sales.SalesDeliveryNote WHERE Id = @DeliveryNoteId;
END;
