CREATE OR ALTER PROCEDURE core.usp_ValueList_Get
    @Id int
AS
BEGIN
    -- O lista de valori cu grupele si valorile ei (inclusiv cele inactive): antetul, grupele (cu arborele), valorile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT l.Id, l.Code, l.Name, l.ProducerPartnerId, p.Name AS ProducerName, l.IsActive, l.RowVersion,
           (SELECT COUNT(*) FROM core.ValueListGroup AS g WHERE g.ValueListId = l.Id AND g.IsActive = 1) AS Groups,
           (SELECT COUNT(*) FROM core.ValueListValue AS v WHERE v.ValueListId = l.Id AND v.IsActive = 1) AS Vals
    FROM core.ValueList AS l
    LEFT JOIN core.Partner AS p ON p.Id = l.ProducerPartnerId
    WHERE l.Id = @Id;
    IF @@ROWCOUNT = 0
        THROW 50027, N'Lista de valori nu există.', 1;

    SELECT g.Id, g.ValueListId, g.ParentId, g.Code, g.Name, g.Depth, g.SortOrder, g.IsActive, g.RowVersion
    FROM core.ValueListGroup AS g WHERE g.ValueListId = @Id ORDER BY g.Depth, g.SortOrder, g.Name, g.Id;

    SELECT v.Id, v.ValueListId, v.GroupId, v.Code, v.Name, v.ColorHex, v.SortOrder, v.IsActive, v.RowVersion
    FROM core.ValueListValue AS v WHERE v.ValueListId = @Id ORDER BY v.SortOrder, v.Name, v.Id;
END;
