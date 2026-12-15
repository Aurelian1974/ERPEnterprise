CREATE OR ALTER PROCEDURE core.usp_ItemFamily_CnPreview
    @Id     int,
    @CnCode varchar(8) = NULL
AS
BEGIN
    -- Inainte de salvarea unui cod NC8 nou pe familie (A6 3.6): cate articole il preiau si cate raman cu codul propriu.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT SUM(CASE WHEN i.CnCodeOverridden = 0 AND ISNULL(i.CnCode, '') <> ISNULL(@CnCode, '') THEN 1 ELSE 0 END) AS WillChange,
           SUM(CASE WHEN i.CnCodeOverridden = 1 THEN 1 ELSE 0 END) AS KeepOwn
    FROM core.Item AS i
    WHERE i.ItemFamilyId = @Id;
END;
