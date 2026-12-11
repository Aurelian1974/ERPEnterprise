CREATE OR ALTER FUNCTION fa.tvf_AssetCountDocument (@DocumentType varchar(40), @DocumentId bigint)
RETURNS TABLE
AS
-- Documentul generat de o rezolvare a inventarului (02.15 M7 3.3; pasul M7.3): numarul (NULL in ciorna), starea si daca e validat (intrarea are
-- starea 2 la validare, celelalte 3). Inchiderea inventarului cere toate documentele validate (65861).
RETURN
    SELECT x.Number, x.Status, CAST(CASE WHEN x.Status = x.ValidStatus THEN 1 ELSE 0 END AS bit) AS IsValidated
    FROM (
        SELECT Number, Status, CAST(3 AS tinyint) AS ValidStatus FROM fa.AssetDisposal
        WHERE @DocumentType = 'FixedAssets.AssetDisposal' AND Id = @DocumentId
        UNION ALL
        SELECT Number, Status, 3 FROM fa.InUseOperation
        WHERE @DocumentType IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseWriteOff') AND Id = @DocumentId
        UNION ALL
        SELECT Number, Status, 3 FROM fa.AssetTransfer WHERE @DocumentType = 'FixedAssets.AssetTransfer' AND Id = @DocumentId
        UNION ALL
        SELECT Number, Status, 3 FROM fa.AssetValueChange WHERE @DocumentType = 'FixedAssets.AssetValueChange' AND Id = @DocumentId
        UNION ALL
        SELECT Number, Status, 3 FROM fa.AssetConservation WHERE @DocumentType = 'FixedAssets.AssetConservation' AND Id = @DocumentId
        UNION ALL
        SELECT Number, Status, 2 FROM fa.AssetIntake WHERE @DocumentType = 'FixedAssets.AssetIntake' AND Id = @DocumentId
    ) AS x;
