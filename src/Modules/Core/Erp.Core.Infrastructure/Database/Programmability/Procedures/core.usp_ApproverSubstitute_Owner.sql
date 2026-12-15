CREATE OR ALTER PROCEDURE core.usp_ApproverSubstitute_Owner
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Aprobatorul inlocuit de o inlocuire (02.01, 3.4; A2): aplicatia verifica ca cine sterge e chiar acel aprobator sau are dreptul de gestionare; NULL = nu exista.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT UserId FROM core.ApproverSubstitute WHERE Id = @Id AND CompanyId = @CompanyId;
END;
