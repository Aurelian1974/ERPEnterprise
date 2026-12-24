CREATE OR ALTER PROCEDURE fin.usp_ItemGroupAccount_Save
    @CompanyId    int,
    @ItemGroupId  int,
    @AccountKey   varchar(40),
    @AccountCode  nvarchar(20),
    @UserId       int
AS
BEGIN
    -- Contul unei chei (Revenue, Expense, Stock, CostOfSales) pe o grupa de articole a firmei (C2 3.3, macheta c2-05); fara cont, atribuirea se
    -- sterge. Contul e o frunza a planului romanesc (51844); grupa trebuie sa existe (51863).
    -- Cifrele (SP-29): planul (ChartOfAccounts.Kind) 1 romanesc.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF NOT EXISTS (SELECT 1 FROM core.ItemGroup WHERE Id = @ItemGroupId)
        THROW 51863, N'Grupa de articole nu există.', 1;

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
        DELETE FROM fin.ItemGroupAccount WHERE CompanyId = @CompanyId AND ItemGroupId = @ItemGroupId AND AccountKey = @AccountKey;
    ELSE IF EXISTS (SELECT 1 FROM fin.ItemGroupAccount WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId AND ItemGroupId = @ItemGroupId AND AccountKey = @AccountKey)
        UPDATE fin.ItemGroupAccount SET AccountId = @AccountId, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId AND ItemGroupId = @ItemGroupId AND AccountKey = @AccountKey;
    ELSE
        INSERT INTO fin.ItemGroupAccount (CompanyId, ItemGroupId, AccountKey, AccountId, CreatedBy) VALUES (@CompanyId, @ItemGroupId, @AccountKey, @AccountId, @UserId);
    COMMIT TRANSACTION;
END;
