CREATE OR ALTER PROCEDURE fa.usp_AssetLabel_Print
    @CompanyId      int,
    @UserId         int,
    @Assets         fa.AssetIdList READONLY,
    @LabelFormatId  int = NULL,
    @OutputKind     tinyint,
    @Copies         smallint
AS
BEGIN
    -- Etichetele fiselor (02.15 M2 3.10; pasul M2.7g): datele de tiparit si jurnalul tiparirii, in tranzactia aplicatiei. Formatul e cel cerut sau al grupei
    -- fiecarei fise, altfel primul format activ (ET-50x25). Fisele trebuie sa fie ale firmei (65015) si cu numar de inventar, in starile 1–4 (65122).
    -- OutputKind: 1 PDF, 2 ZPL. Primul set: formatele folosite; al doilea: etichetele, in ordinea numerelor de inventar.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 65114, N'Tiparirea etichetelor ruleaza in tranzactia aplicatiei.', 1;
    IF EXISTS (SELECT 1 FROM @Assets AS i LEFT JOIN fa.Asset AS a ON a.Id = i.Id AND a.CompanyId = @CompanyId WHERE a.Id IS NULL)
        THROW 65015, N'Fisa nu exista in firma curenta.', 1;
    IF EXISTS (SELECT 1 FROM @Assets AS i JOIN fa.Asset AS a ON a.Id = i.Id WHERE a.Status NOT IN (1, 2, 3, 4) OR a.InventoryNumber IS NULL)
        THROW 65122, N'Etichetele se tiparesc doar pentru fisele active, cu numar de inventar.', 1;
    IF @LabelFormatId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.LabelFormat WHERE Id = @LabelFormatId AND IsActive = 1)
        THROW 65015, N'Formatul de eticheta nu exista sau este inactiv.', 1;

    DECLARE @Default int = (SELECT TOP (1) Id FROM fa.LabelFormat WHERE IsActive = 1 ORDER BY IsSystem DESC, CASE WHEN CodeKey = 'ET-50X25' THEN 0 ELSE 1 END, CodeKey);
    IF @Default IS NULL
        THROW 65015, N'Nu exista niciun format de eticheta activ.', 1;

    DECLARE @Chosen TABLE (AssetId bigint NOT NULL PRIMARY KEY, LabelFormatId int NOT NULL);
    INSERT INTO @Chosen (AssetId, LabelFormatId)
    SELECT a.Id, COALESCE(@LabelFormatId, gf.Id, @Default)
    FROM @Assets AS i
    JOIN fa.Asset AS a ON a.Id = i.Id
    JOIN fa.AssetGroup AS g ON g.Id = a.AssetGroupId
    LEFT JOIN fa.LabelFormat AS gf ON gf.Id = g.LabelFormatId AND gf.IsActive = 1;

    INSERT INTO fa.AssetLabelPrint (CompanyId, AssetId, LabelFormatId, OutputKind, Copies, IsReprint, PrintedBy)
    SELECT @CompanyId, c.AssetId, c.LabelFormatId, @OutputKind, @Copies,
           CASE WHEN EXISTS (SELECT 1 FROM fa.AssetLabelPrint AS p WHERE p.AssetId = c.AssetId) THEN 1 ELSE 0 END, @UserId
    FROM @Chosen AS c;

    SELECT f.Id, f.Code, f.Symbology, f.WidthMm, f.HeightMm, f.Fields
    FROM fa.LabelFormat AS f
    WHERE f.Id IN (SELECT LabelFormatId FROM @Chosen);

    SELECT a.Id AS AssetId, c.LabelFormatId, a.InventoryNumber, a.Name, co.Name AS CompanyName, l.Name AS LocationName, a.CommissioningDate
    FROM @Chosen AS c
    JOIN fa.Asset AS a ON a.Id = c.AssetId
    JOIN core.Company AS co ON co.Id = a.CompanyId
    OUTER APPLY (SELECT TOP (1) p.LocationId FROM fa.AssetPlacement AS p WHERE p.AssetId = a.Id AND p.ValidTo IS NULL) AS pl
    LEFT JOIN core.Location AS l ON l.Id = pl.LocationId
    ORDER BY a.InventoryNumberKey;
END;
