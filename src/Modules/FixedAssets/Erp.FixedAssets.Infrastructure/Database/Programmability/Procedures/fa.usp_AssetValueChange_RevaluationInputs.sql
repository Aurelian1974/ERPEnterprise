CREATE OR ALTER PROCEDURE fa.usp_AssetValueChange_RevaluationInputs
    @CompanyId  int,
    @Id         bigint,
    @Preview    bit = 0
AS
BEGIN
    -- Intrarile calculatorului reevaluarii (02.15 M4 3.2, pasul M4.4), citite inainte de validare: metoda firmei (RevaluationMethod, M1 3.11), apoi pe
    -- fiecare linie si regim reevaluat (BOOK, IFRS daca fisa il are, TAX numai pe grupele cu RevaluationAffectsTax) valoarea justa si soldurile din
    -- jurnal: brut, amortizare, depreciere, rezerva si rezultatul recunoscut de reevaluarile anterioare (net, din randurile REVALUATION: partea care nu
    -- a trecut prin rezerva; negativ = cheltuiala 6813 de recuperat prin 7813 la o crestere ulterioara).
    -- Cu @Preview = 1 (previzualizarea reevaluarii in masa, M4.5) liniile fara valoare justa lipsesc; la validare ele opresc documentul (65406).
    -- Grupa si conturile ei insotesc fiecare rand, pentru nota pe grupa din previzualizare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Preview = 0 AND EXISTS (SELECT 1 FROM fa.AssetValueChangeLine WHERE AssetValueChangeId = @Id AND RecoverableValue IS NULL)
        THROW 65406, N'Documentul se validează doar întreg: completați valoarea justă pe fiecare fișă sau scoateți fișele fără valoare.', 1;

    SELECT ISNULL((SELECT RevaluationMethod FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId), 1) AS Method;

    SELECT l.Id AS LineId, l.AssetId, a.InventoryNumber, b.BookCode, l.RecoverableValue AS FairValue, ISNULL(v.GrossValue, 0) AS GrossValue,
           ISNULL(v.AccumulatedDepreciation, 0) AS AccumulatedDepreciation, ISNULL(v.Impairment, 0) AS Impairment,
           ISNULL(v.RevaluationReserve, 0) AS RevaluationReserve,
           ISNULL((SELECT SUM(g.GrossDelta - g.DepreciationDelta - g.ImpairmentDelta - g.ReserveDelta)
                   FROM fa.AssetLedger AS g
                   WHERE g.AssetId = b.AssetId AND g.BookCode = b.BookCode AND g.MovementType = 'REVALUATION'), 0) AS PriorResult,
           gr.Id AS AssetGroupId, gr.Code AS AssetGroupCode, gr.AssetAccountCode, gr.DepreciationAccountCode, gr.ImpairmentAccountCode,
           gr.RevaluationReserveAccountCode AS ReserveAccountCode, l.ReplacementCost
    FROM fa.AssetValueChangeLine AS l
    JOIN fa.AssetValueChange AS d ON d.Id = l.AssetValueChangeId AND d.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    JOIN fa.AssetGroup AS gr ON gr.Id = a.AssetGroupId
    JOIN fa.AssetBook AS b ON b.AssetId = l.AssetId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = b.AssetId AND v.BookCode = b.BookCode
    WHERE l.AssetValueChangeId = @Id AND l.RecoverableValue IS NOT NULL AND (b.BookCode IN ('BOOK', 'IFRS') OR (b.BookCode = 'TAX' AND gr.RevaluationAffectsTax = 1))
    ORDER BY l.LineNumber, b.BookCode;
END;
