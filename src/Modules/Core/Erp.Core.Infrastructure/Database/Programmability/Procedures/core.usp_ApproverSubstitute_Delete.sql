CREATE OR ALTER PROCEDURE core.usp_ApproverSubstitute_Delete
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Sterge o inlocuire (02.01, 3.4; A2); 50069 daca nu exista. Deciziile deja luate de inlocuitor raman in jurnalul modulului (OnBehalfOfUserId).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM core.ApproverSubstitute WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @@ROWCOUNT = 0
        THROW 50069, N'Înlocuirea nu există.', 1;
END;
