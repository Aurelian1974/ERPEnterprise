CREATE OR ALTER PROCEDURE core.usp_PaymentMethod_List
AS
BEGIN
    -- Modalitatile de plata ale instalarii (02.03, V1 3.8; Nucleu 3.5), cu codul UNCL 4461 si denumirea lui; apoi codurile UNCL active, pentru alegere.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.Id, m.Code, m.Name, m.PaymentMeansCode, c.NameRo AS PaymentMeansName, m.Kind, m.RequiresImmediatePayment, m.IsSystem, m.IsActive,
           m.SortOrder, m.RowVersion
    FROM core.PaymentMethod AS m
    JOIN core.PaymentMeansCode AS c ON c.Code = m.PaymentMeansCode
    ORDER BY m.SortOrder, m.Code;

    SELECT Code, NameRo, NameEn FROM core.PaymentMeansCode WHERE IsActive = 1 ORDER BY CASE WHEN Code = 'ZZZ' THEN 1 ELSE 0 END, LEN(Code), Code;
END;
