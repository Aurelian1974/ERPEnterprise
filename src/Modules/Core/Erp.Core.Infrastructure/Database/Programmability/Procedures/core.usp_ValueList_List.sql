CREATE OR ALTER PROCEDURE core.usp_ValueList_List
AS
BEGIN
    -- Listele de valori (02.01, 3.3.1) cu numarul de grupe si de valori active si cu producatorul (lista fabricantului, daca are).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id, l.Code, l.Name, l.ProducerPartnerId, p.Name AS ProducerName, l.IsActive, l.RowVersion,
           (SELECT COUNT(*) FROM core.ValueListGroup AS g WHERE g.ValueListId = l.Id AND g.IsActive = 1) AS Groups,
           (SELECT COUNT(*) FROM core.ValueListValue AS v WHERE v.ValueListId = l.Id AND v.IsActive = 1) AS Vals
    FROM core.ValueList AS l
    LEFT JOIN core.Partner AS p ON p.Id = l.ProducerPartnerId
    ORDER BY l.IsActive DESC, l.Name, l.Id;
END;
