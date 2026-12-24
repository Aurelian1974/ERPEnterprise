CREATE OR ALTER PROCEDURE fin.usp_WarehouseAccount_Save
    @CompanyId    int,
    @WarehouseId  int,
    @AccountCode  nvarchar(20),
    @IsOverride   bit,
    @UserId       int
AS
BEGIN
    -- Contul de stoc al unei gestiuni a firmei (C2 3.3, macheta c2-05); fara cont, atribuirea se sterge. IsOverride = 1: contul gestiunii castiga
    -- inaintea grupei articolului (357 consignatie, 354 la terti, 8033 in custodie). Gestiunea e o valoare WAREHOUSE a firmei (51864); contul e
    -- o frunza a planului romanesc (51844).
    -- Cifrele (SP-29): planul (ChartOfAccounts.Kind) 1 romanesc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.DimensionValue WHERE Id = @WarehouseId AND DimensionType = 'WAREHOUSE' AND CompanyId = @CompanyId)
        THROW 51864, N'Gestiunea nu există în firma curentă.', 1;

    DECLARE @AccountId int;
    IF NULLIF(@AccountCode, N'') IS NOT NULL
    BEGIN
        SET @AccountId = (SELECT a.Id FROM fin.GlAccount AS a JOIN fin.ChartOfAccounts AS c ON c.Id = a.ChartId AND c.Kind = 1
                          WHERE a.CodeKey = UPPER(@AccountCode) AND a.IsPostable = 1);
        IF @AccountId IS NULL
        BEGIN
            DECLARE @Message nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Contul ', @AccountCode, N' nu există sau are analitice.'));
            THROW 51844, @Message, 1;
        END;
    END;

    BEGIN TRANSACTION;
    IF @AccountId IS NULL
        DELETE FROM fin.WarehouseAccount WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId;
    ELSE IF EXISTS (SELECT 1 FROM fin.WarehouseAccount WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId)
        UPDATE fin.WarehouseAccount SET AccountId = @AccountId, IsOverride = @IsOverride, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId AND WarehouseId = @WarehouseId;
    ELSE
        INSERT INTO fin.WarehouseAccount (CompanyId, WarehouseId, AccountId, IsOverride, CreatedBy) VALUES (@CompanyId, @WarehouseId, @AccountId, @IsOverride, @UserId);
    COMMIT TRANSACTION;
END;
