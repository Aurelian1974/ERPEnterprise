CREATE OR ALTER PROCEDURE core.usp_TradeNomenclature_List
AS
BEGIN
    -- Nomenclatoarele mici de comert exterior (02.04 A6 3.7, ecranul a6-09): termenii de livrare, natura tranzactiei, transportul.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT Code, NameRo, NameEn, MainCarriagePaidBySeller, InsurancePaidBySeller, IsActive FROM core.DeliveryTerm ORDER BY Code;
    SELECT Code, ParentCode, NameRo, NameEn, IsActive FROM core.TransactionNature ORDER BY Code;
    SELECT Code, CAST(NULL AS varchar(3)) AS ParentCode, NameRo, NameEn, IsActive FROM core.TransportMode ORDER BY Code;
END;
