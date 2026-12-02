CREATE OR ALTER PROCEDURE purch.usp_PurchaseOrder_Submit
    @CompanyId int,
    @Id        bigint,
    @Number    nvarchar(30) = NULL,
    @ActorId   int
AS
BEGIN
    -- Trimite o comanda din ciorna spre aprobare (02.04, A3 4.2). Numarul (seria CF) l-a alocat handlerul in aceeasi tranzactie; se scrie doar daca
    -- comanda nu are deja unul. Nivelul cerut = cel mai mare nivel al regulilor active pentru comenzi al carui prag e atins de NetAmountRon (A2 3.2, regula 1;
    -- baza 2 = cea mai mare linie), pe regulile centrului de cost cand toate liniile il au pe acelasi. Fara reguli atinse, comanda se aproba automat
    -- (RequiredLevel = 0, starea 5). Altfel starea 2, nivelul curent 1. Comanda nu e ciorna: 53201; fara linii: 53016; furnizor blocat: 53010; lipseste: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @OldNumber nvarchar(30), @PartnerId int, @NetRon decimal(19,4), @Net decimal(19,4);
    SELECT @Status = [Status], @OldNumber = Number, @PartnerId = PartnerId, @NetRon = NetAmountRon, @Net = NetAmount
    FROM purch.PurchaseOrder WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 53017, N'Comanda nu există.', 1;
    IF @Status <> 1
        THROW 53201, N'Doar o comandă în ciornă se poate trimite spre aprobare.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.PurchaseOrderLine WHERE OrderId = @Id)
        THROW 53016, N'Comanda trebuie să aibă cel puțin o linie.', 1;
    IF EXISTS (SELECT 1 FROM purch.SupplierTerms WHERE CompanyId = @CompanyId AND PartnerId = @PartnerId AND IsBlocked = 1)
        THROW 53010, N'Furnizorul este blocat pentru comenzi noi.', 1;
    IF @OldNumber IS NULL AND NULLIF(@Number, N'') IS NULL
        THROW 53016, N'Comanda trebuie să primească un număr la trimiterea spre aprobare.', 1;

    DECLARE @CostCenter int = (SELECT CASE WHEN COUNT(DISTINCT ISNULL(CostCenterId, 0)) = 1 THEN MAX(CostCenterId) END FROM purch.PurchaseOrderLine WHERE OrderId = @Id);
    DECLARE @MaxLineRon decimal(19,4) = (SELECT MAX(NetAmount) FROM purch.PurchaseOrderLine WHERE OrderId = @Id) * CASE WHEN @Net = 0 THEN 1 ELSE @NetRon / @Net END;
    DECLARE @Required tinyint = ISNULL((SELECT MAX(s.[Level]) FROM purch.fn_ApprovalSteps(@CompanyId, 'PurchaseOrder', @CostCenter) AS s
                                        WHERE (s.Basis = 1 AND s.ThresholdRon <= @NetRon) OR (s.Basis = 2 AND s.ThresholdRon <= @MaxLineRon)), 0);
    DECLARE @NewStatus tinyint = CASE WHEN @Required = 0 THEN 5 ELSE 2 END;

    UPDATE purch.PurchaseOrder
    SET Number = ISNULL(Number, @Number), [Status] = @NewStatus, RequiredLevel = @Required, CurrentLevel = CASE WHEN @Required = 0 THEN 0 ELSE 1 END,
        ApprovedNetAmountRon = CASE WHEN @Required = 0 THEN NetAmountRon END, SubmittedAt = SYSUTCDATETIME(), SubmittedBy = @ActorId,
        ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    WHERE Id = @Id;

    DECLARE @LogReason nvarchar(500) = CASE WHEN @Required = 0 THEN N'Aprobată automat, sub pragul nivelului 1' END;
    EXEC core.usp_DocumentStatusLog_Write @CompanyId = @CompanyId, @Module = 'purch', @DocumentType = 'Purchasing.PurchaseOrder', @DocumentId = @Id,
        @FromStatus = 1, @ToStatus = @NewStatus, @Reason = @LogReason, @UserId = @ActorId;

    SELECT Id, Number, [Status], RequiredLevel, CurrentLevel, NetAmountRon, PartnerId, RowVersion FROM purch.PurchaseOrder WHERE Id = @Id;
END;
