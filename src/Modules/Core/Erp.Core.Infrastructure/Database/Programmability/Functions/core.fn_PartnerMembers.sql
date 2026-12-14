CREATE OR ALTER FUNCTION core.fn_PartnerMembers (@PartnerId int)
RETURNS TABLE
AS
-- Grupul partenerului efectiv (02.01, 3.6 punctul 7; N5.6): partenerul efectiv al lui @PartnerId (urmand lantul MergedIntoId pana la cel neunit) si toate
-- inregistrarile unite in el, direct sau prin lant. Un partener neunit si fara unificari intoarce numai pe el. Modulele il folosesc pentru soldul,
-- fisa si rapoartele pe partenerul efectiv (NUCLEU §7, lista inchisa D1).
RETURN
    WITH Up AS (
        SELECT Id, MergedIntoId, 0 AS Depth FROM core.[Partner] WHERE Id = @PartnerId
        UNION ALL
        SELECT x.Id, x.MergedIntoId, u.Depth + 1 FROM core.[Partner] AS x JOIN Up AS u ON x.Id = u.MergedIntoId WHERE u.Depth < 50),
    Down AS (
        SELECT Id, 0 AS Depth FROM Up WHERE MergedIntoId IS NULL
        UNION ALL
        SELECT x.Id, d.Depth + 1 FROM core.[Partner] AS x JOIN Down AS d ON x.MergedIntoId = d.Id WHERE d.Depth < 50)
    SELECT Id AS PartnerId FROM Down;
