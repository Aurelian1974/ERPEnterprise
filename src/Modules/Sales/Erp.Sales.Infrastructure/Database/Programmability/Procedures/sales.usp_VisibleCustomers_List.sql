CREATE OR ALTER PROCEDURE sales.usp_VisibleCustomers_List
    @CompanyId int,
    @UserId    int,
    @OnDate    date
AS
BEGIN
    -- Clientii vizibili ai utilizatorului (02.03, V1 3.7), pentru soldurile Finantelor (F3 8, rolul „Agent de vanzari”): 1) scopul (1 toti clientii, fara
    -- restrictie); 2) la scop 2 sau 3, clientii din portofoliul lui (si al echipei, la scop 2).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    SELECT ISNULL(@Scope, 1) AS Scope;
    SELECT DISTINCT v.PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @OnDate) AS v WHERE ISNULL(@Scope, 1) <> 1;
END;
