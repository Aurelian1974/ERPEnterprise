-- Pragul de salariati de la care un sediu secundar se inregistreaza fiscal ca platitor de salarii (02.01, 3.1.1), pe perioade:
-- 5 salariati in Codul de procedura fiscala (Legea 207/2015) pana la 31.12.2025; 1 salariat din 01.01.2026 (Legea 245/2025,
-- procedura OPANAF 508/2026, formularul 060). core.fn_SecondaryEstablishmentStatus ia regula valabila la data ceruta. MERGE pe ValidFrom.
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.SecondaryEstablishmentRule AS target
USING (VALUES
    (CAST('20160101' AS date), CAST(5 AS smallint), N'Codul de procedură fiscală (Legea 207/2015), forma anterioară Legii 245/2025'),
    (CAST('20260101' AS date), CAST(1 AS smallint), N'Legea 245/2025; OPANAF 508/2026 (formularul 060)')
) AS source (ValidFrom, MinEmployees, LegalReference)
ON target.ValidFrom = source.ValidFrom
WHEN MATCHED AND (target.MinEmployees <> source.MinEmployees OR target.LegalReference <> source.LegalReference) THEN
    UPDATE SET MinEmployees = source.MinEmployees, LegalReference = source.LegalReference
WHEN NOT MATCHED BY TARGET THEN
    INSERT (ValidFrom, MinEmployees, LegalReference) VALUES (source.ValidFrom, source.MinEmployees, source.LegalReference);
