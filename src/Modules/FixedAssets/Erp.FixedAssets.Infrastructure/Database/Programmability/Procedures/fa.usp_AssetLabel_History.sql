CREATE OR ALTER PROCEDURE fa.usp_AssetLabel_History
    @CompanyId  int,
    @AssetId    bigint
AS
BEGIN
    -- Jurnalul etichetelor unei fise (02.15 M2 3.10; pasul M2.7g): cand, de cine, cate exemplare, formatul, PDF sau ZPL, tiparire sau retiparire.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.PrintedAt, u.DisplayName AS PrintedBy, f.Code AS LabelFormatCode, p.OutputKind, p.Copies, p.IsReprint
    FROM fa.AssetLabelPrint AS p
    JOIN fa.LabelFormat AS f ON f.Id = p.LabelFormatId
    JOIN core.[User] AS u ON u.Id = p.PrintedBy
    WHERE p.CompanyId = @CompanyId AND p.AssetId = @AssetId
    ORDER BY p.PrintedAt DESC, p.Id DESC;
END;
