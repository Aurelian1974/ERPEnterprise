CREATE OR ALTER PROCEDURE purch.usp_PurchaseRequest_Submit
    @CompanyId int,
    @Id        bigint,
    @Number    nvarchar(30),
    @Value     decimal(19,4),
    @MaxLine   decimal(19,4),
    @RowVersion binary(8),
    @UserId    int
AS
BEGIN
    -- Trimiterea la aprobare (02.04 A2 3.2 regula 1, 4.1 pasul 2): numarul, valoarea estimata, nivelul cerut din regulile „PurchaseRequest” (pe centrul de cost
    -- al antetului); peste pragul nivelului 2 justificarea e obligatorie (53101). Sub pragul nivelului 1 sau fara reguli: aprobat automat, cu mentiunea in istoric.
    -- Valoarea si cea mai mare linie vin calculate de aplicatie, cu rotunjirea firmei, din ciorna cu versiunea data; ciorna schimbata intre timp: 53014.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @CostCenter int, @Justification nvarchar(1000), @Current binary(8);
    SELECT @Status = [Status], @Current = RowVersion, @CostCenter = CostCenterId, @Justification = Justification
    FROM purch.PurchaseRequest WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Referatul nu există.', 1;
    IF @Status <> 1
        THROW 53102, N'Doar o ciornă se trimite la aprobare.', 1;
    IF @RowVersion IS NULL OR @Current <> @RowVersion
        THROW 53014, N'Referatul a fost modificat de alt utilizator; reîncărcați datele.', 1;

    DECLARE @Required tinyint = ISNULL((SELECT MAX(s.[Level]) FROM purch.fn_ApprovalSteps(@CompanyId, 'PurchaseRequest', @CostCenter) AS s
                                        WHERE (s.Basis = 1 AND s.ThresholdRon <= @Value) OR (s.Basis = 2 AND s.ThresholdRon <= @MaxLine)), 0);
    IF @Required >= 2 AND NULLIF(LTRIM(RTRIM(@Justification)), N'') IS NULL
        THROW 53101, N'Valoarea referatului atinge pragul nivelului 2: justificarea este obligatorie.', 1;

    DECLARE @NewStatus tinyint = CASE WHEN @Required = 0 THEN 3 ELSE 2 END;
    UPDATE purch.PurchaseRequest
    SET Number = ISNULL(Number, @Number), [Status] = @NewStatus, EstimatedValueRon = @Value, RequiredLevel = @Required, CurrentLevel = CASE WHEN @Required = 0 THEN 0 ELSE 1 END,
        SubmittedAt = SYSUTCDATETIME(), SubmittedBy = @UserId, ApprovedAt = CASE WHEN @Required = 0 THEN SYSUTCDATETIME() END,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
    WHERE Id = @Id AND CompanyId = @CompanyId;
    UPDATE purch.PurchaseRequestLine SET ApprovedQty = Qty WHERE RequestId = @Id AND LineStatus = 1;

    DECLARE @Reason nvarchar(200) = CASE WHEN @Required = 0 THEN N'Aprobat automat, sub pragul nivelului 1' END;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseRequest', @DocumentId = @Id,
        @FromStatus = 1, @ToStatus = @NewStatus, @Reason = @Reason, @UserId = @UserId;

    SELECT Id, Number, [Status], CurrentLevel, RequiredLevel, EstimatedValueRon, RowVersion FROM purch.PurchaseRequest WHERE Id = @Id AND CompanyId = @CompanyId;
END;
