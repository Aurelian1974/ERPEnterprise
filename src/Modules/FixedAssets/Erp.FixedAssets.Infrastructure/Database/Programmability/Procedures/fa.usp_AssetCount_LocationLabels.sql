CREATE OR ALTER PROCEDURE fa.usp_AssetCount_LocationLabels
    @CompanyId      int,
    @Id             bigint,
    @LabelFormatId  int = NULL
AS
BEGIN
    -- Etichetele locatiilor unui inventar (02.15 M7 3.2, pagina de scanare alege locatia scanand eticheta ei; pasul M7.2; plan 5.1, E20): formatul
    -- ales sau cel implicit (aceeasi regula ca la etichetele fiselor) si locatiile perimetrului (fara randuri in perimetru = toate locatiile active).
    -- Nu jurnalizeaza nicio tiparire: eticheta locatiei nu tine de o fisa. Formatul inexistent sau inactiv (ori niciun format activ) = primul rezultat
    -- gol; handler-ul il raporteaza ca FA_NOT_FOUND (interogarea nu trece prin maparea erorilor SQL).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Format int = COALESCE(@LabelFormatId,
        (SELECT TOP (1) Id FROM fa.LabelFormat WHERE IsActive = 1 ORDER BY IsSystem DESC, CASE WHEN CodeKey = 'ET-50X25' THEN 0 ELSE 1 END, CodeKey));

    SELECT f.Id, f.Code, f.Symbology, f.WidthMm, f.HeightMm, f.Fields
    FROM fa.LabelFormat AS f
    WHERE f.Id = @Format AND f.IsActive = 1;

    SELECT loc.Id, loc.Code, loc.Name
    FROM fa.AssetCount AS c
    JOIN core.Location AS loc ON loc.CompanyId = c.CompanyId
    WHERE c.Id = @Id AND c.CompanyId = @CompanyId
      AND (EXISTS (SELECT 1 FROM fa.AssetCountLocation AS pl WHERE pl.AssetCountId = c.Id AND pl.LocationId = loc.Id)
           OR (loc.IsActive = 1 AND NOT EXISTS (SELECT 1 FROM fa.AssetCountLocation AS pl WHERE pl.AssetCountId = c.Id)))
    ORDER BY loc.CodeKey;
END;
