CREATE OR ALTER PROCEDURE purch.usp_ReceiptCommittee_Get
    @CompanyId   int,
    @WarehouseId int
AS
BEGIN
    -- Comisia de recepție a gestiunii (02.04, A4 3.4): membrii activi, presedintele primul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.UserId, m.[Role]
    FROM purch.ReceiptCommitteeMember AS m
    WHERE m.CompanyId = @CompanyId AND m.WarehouseId = @WarehouseId AND m.IsActive = 1
    ORDER BY m.[Role], m.UserId;
END;
