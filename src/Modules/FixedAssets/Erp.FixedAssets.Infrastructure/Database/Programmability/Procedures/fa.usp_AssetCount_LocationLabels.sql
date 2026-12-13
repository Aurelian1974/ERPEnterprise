CREATE OR ALTER PROCEDURE fa.usp_AssetCount_LocationLabels
    @CompanyId      int,
    @Id             bigint,
    @LabelFormatId  int = NULL
AS
BEGIN
    -- Etichetele locatiilor unui inventar (02.15 M7 3.2, pagina de scanare alege locatia scanand eticheta ei; pasul M7.2; plan 5.1, E20): formatul
    -- ales sau cel implicit (aceeasi regula ca la etichetele fiselor) si locatiile perimetrului (fara randuri in perimetru = toate locatiile active).
    -- Nu jurnalizeaza nicio tiparire: eticheta locatiei nu tine de o fisa.
    SET NOCOUNT ON;

    IF @LabelFormatId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.LabelFormat WHERE Id = @LabelFormatId AND IsActive = 1)
        THROW 65015, N'Formatul de eticheta nu exista sau este inactiv.', 1;
    DECLARE @Format int = COALESCE(@LabelFormatId,
        (SELECT TOP (1) Id FROM fa.LabelFormat WHERE IsActive = 1 ORDER BY IsSystem DESC, CASE WHEN CodeKey = 'ET-50X25' THEN 0 ELSE 1 END, CodeKey));
    IF @Format IS NULL
        THROW 65015, N'Nu exista niciun format de eticheta activ.', 1;

    SELECT f.Id, f.Code, f.Symbology, f.WidthMm, f.HeightMm, f.Fields
    FROM fa.LabelFormat AS f
    WHERE f.Id = @Format;

    SELECT loc.Id, loc.Code, loc.Name
    FROM fa.AssetCount AS c
    JOIN core.Location AS loc ON loc.CompanyId = c.CompanyId
    WHERE c.Id = @Id AND c.CompanyId = @CompanyId
      AND (EXISTS (SELECT 1 FROM fa.AssetCountLocation AS pl WHERE pl.AssetCountId = c.Id AND pl.LocationId = loc.Id)
           OR (loc.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation AS pl WHERE pl.AssetCountId = c.Id)))
    ORDER BY loc.CodeKey;
END;
