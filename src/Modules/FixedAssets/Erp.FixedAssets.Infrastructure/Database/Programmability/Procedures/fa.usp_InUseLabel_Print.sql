CREATE OR ALTER PROCEDURE fa.usp_InUseLabel_Print
    @CompanyId      int,
    @UserId         int,
    @Records        fa.InUseRecordIdList READONLY,
    @LabelFormatId  int = NULL,
    @OutputKind     tinyint,
    @Copies         smallint
AS
BEGIN
    -- Etichetele obiectelor de inventar in folosinta (02.15 M7 4.3; plan 5.1, E9b): acelasi format ca la mijloacele fixe (cel cerut, altfel primul format
    -- activ, ET-50x25), codul = numarul individual al pozitiei, altfel codul articolului (ca in lista de inventar). Pozitiile trebuie sa fie ale firmei
    -- (65015). OutputKind: 1 PDF, 2 ZPL. Primul set: formatul; al doilea: etichetele, in ordinea codurilor. Tiparirea intra in jurnal.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 65114, N'Tiparirea etichetelor ruleaza in tranzactia aplicatiei.', 1;
    IF EXISTS (SELECT 1 FROM @Records AS x LEFT JOIN fa.InUseRecord AS r ON r.Id = x.Id AND r.CompanyId = @CompanyId WHERE r.Id IS NULL)
        THROW 65015, N'Pozitia in folosinta nu exista in firma curenta.', 1;
    IF @LabelFormatId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM fa.LabelFormat WHERE Id = @LabelFormatId AND IsActive = 1)
        THROW 65015, N'Formatul de eticheta nu exista sau este inactiv.', 1;

    DECLARE @Format int = COALESCE(@LabelFormatId,
        (SELECT TOP (1) Id FROM fa.LabelFormat WHERE IsActive = 1 ORDER BY IsSystem DESC, CASE WHEN CodeKey = 'ET-50X25' THEN 0 ELSE 1 END, CodeKey));
    IF @Format IS NULL
        THROW 65015, N'Nu exista niciun format de eticheta activ.', 1;

    INSERT INTO fa.InUseLabelPrint (CompanyId, InUseRecordId, LabelFormatId, OutputKind, Copies, IsReprint, PrintedBy)
    SELECT @CompanyId, x.Id, @Format, @OutputKind, @Copies,
           CASE WHEN EXISTS (SELECT 1 FROM fa.InUseLabelPrint AS p WHERE p.InUseRecordId = x.Id) THEN 1 ELSE 0 END, @UserId
    FROM @Records AS x;

    SELECT f.Id, f.Code, f.Symbology, f.WidthMm, f.HeightMm, f.Fields
    FROM fa.LabelFormat AS f
    WHERE f.Id = @Format;

    SELECT r.Id AS InUseRecordId, @Format AS LabelFormatId, CAST(ISNULL(r.IndividualNumber, i.Code) AS nvarchar(40)) AS Code, i.Name,
           co.Name AS CompanyName, l.Name AS LocationName, r.PlacedOn
    FROM @Records AS x
    JOIN fa.InUseRecord AS r ON r.Id = x.Id
    JOIN core.Item AS i ON i.Id = r.ItemId
    JOIN core.Company AS co ON co.Id = r.CompanyId
    LEFT JOIN core.Location AS l ON l.Id = r.LocationId
    ORDER BY ISNULL(r.IndividualNumberKey, UPPER(i.Code)), r.Id;
END;
