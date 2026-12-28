CREATE OR ALTER FUNCTION fin.fn_OpenItem_DueParts (@OpenItemId bigint, @DueDate date, @Rest decimal(19,2))
RETURNS TABLE
AS
RETURN
    -- Restul unei partide (@Rest, cu semnul ei, la orice data) asezat pe scadente (02.02, F3 3.1; R254): alocarile sting ratele in ordinea scadentei, deci
    -- restul e al ultimelor rate. O partida fara rate intoarce un singur rand, cu @DueDate si tot restul; ratele stinse nu apar.
    -- Later = restul ratelor de dupa aceasta, pentru sumele calculate din rest (lei, valuta de referinta): valoarea randului e diferenta dintre valoarea
    -- lui (Later + Amount) si a lui Later, ca randurile sa dea exact valoarea intregului rest.
    SELECT x.DueDate, CAST(SIGN(@Rest) * x.Part AS decimal(19,2)) AS Amount, CAST(SIGN(@Rest) * x.Later AS decimal(19,2)) AS Later
    FROM (SELECT ISNULL(y.DueDate, @DueDate) AS DueDate, y.Later,
              CASE WHEN y.Size IS NULL OR ABS(@Rest) - y.Later < y.Size THEN ABS(@Rest) - y.Later ELSE y.Size END AS Part
          FROM (SELECT s.DueDate, ABS(s.Amount) AS Size,
                    ISNULL(SUM(ABS(s.Amount)) OVER (ORDER BY s.DueDate DESC, s.Id DESC ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS Later
                FROM (VALUES (@OpenItemId)) AS i (Id)
                LEFT JOIN fin.OpenItemSchedule AS s ON s.OpenItemId = i.Id) AS y) AS x
    WHERE x.Part > 0;
