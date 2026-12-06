CREATE OR ALTER PROCEDURE core.usp_ReportView_List
    @UserId     int,
    @CompanyId  int,
    @ReportCode varchar(80) = NULL
AS
BEGIN
    -- Vizualizarile unui utilizator (02.01, 3.5): cele proprii si cele partajate pe un rol pe care il are in firma; implicita proprie prima.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT v.Id, v.ReportCode, v.[Name], v.FiltersJson, v.ColumnsJson, v.SortJson, v.SharedWithRoleId, v.IsDefault,
           CAST(IIF(v.OwnerUserId = @UserId, 1, 0) AS bit) AS IsOwner, o.DisplayName AS OwnerName, v.RowVersion
    FROM core.ReportView AS v
    JOIN core.[User] AS o ON o.Id = v.OwnerUserId
    WHERE v.CompanyId = @CompanyId AND (@ReportCode IS NULL OR v.ReportCode = @ReportCode)
      AND (v.OwnerUserId = @UserId
           OR EXISTS (SELECT 1 FROM core.UserRoleAssignment AS a
                      WHERE a.UserId = @UserId AND a.RoleId = v.SharedWithRoleId AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId)))
    ORDER BY IIF(v.OwnerUserId = @UserId AND v.IsDefault = 1, 0, 1), v.[Name];
END;
