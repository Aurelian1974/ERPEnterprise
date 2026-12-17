-- Interogare de control (SP-25; R118): randurile salvate inainte de verificarile pe firma (pasii G35-G38) care poarta referinta altei firme.
-- Numai citire (tabele temporare). Se ruleaza in baza clientului inainte de prima actualizare la o versiune cu aceste verificari: ghidul de
-- actualizare, sectiunea 8. Coloanele se citesc din cataloagele bazei, deci scriptul merge si pe o schema mai veche.
--   Referinta = centru de cost, proiect, gestiune, santier, angajat, locatie, depozit, atasament, factura de furnizor sau schema de comision:
--   dupa cheia straina, iar spre alta schema (P1, fara cheie) dupa numele coloanei.
--   Firma randului = CompanyId al lui sau al documentului de care tine (liniile).
-- Primul rezultat: constatarile (gol = in regula). Al doilea: coloanele care nu s-au putut verifica (gol = totul verificat).
SET NOCOUNT ON;

CREATE TABLE #Kind (Name nvarchar(260) COLLATE DATABASE_DEFAULT PRIMARY KEY, Suffix nvarchar(60) COLLATE DATABASE_DEFAULT NULL);
INSERT INTO #Kind (Name, Suffix) VALUES
    (N'core.DimensionValue', NULL), (N'core.Employee', N'%EmployeeId'), (N'core.Location', N'%LocationId'), (N'core.Attachment', N'%AttachmentId'),
    (N'inv.Warehouse', N'%WarehouseId'), (N'inv.Depot', N'%DepotId'), (N'purch.SupplierInvoice', N'SupplierInvoiceId'), (N'sales.CommissionScheme', NULL);

-- Cheile straine cu legatura prin Id (fara cele compuse, care cer deja aceeasi firma).
CREATE TABLE #ForeignKey (TableId int, ColumnId int, ColumnName nvarchar(260) COLLATE DATABASE_DEFAULT, IsNullable bit, TargetId int, TargetColumn nvarchar(260) COLLATE DATABASE_DEFAULT);
INSERT INTO #ForeignKey (TableId, ColumnId, ColumnName, IsNullable, TargetId, TargetColumn)
SELECT f.parent_object_id, c.column_id, c.name, c.is_nullable, f.referenced_object_id, r.name
FROM sys.foreign_keys AS f
JOIN sys.foreign_key_columns AS k ON k.constraint_object_id = f.object_id
JOIN sys.columns AS c ON c.object_id = k.parent_object_id AND c.column_id = k.parent_column_id
JOIN sys.columns AS r ON r.object_id = k.referenced_object_id AND r.column_id = k.referenced_column_id
WHERE f.parent_object_id <> f.referenced_object_id
  AND (SELECT COUNT(*) FROM sys.foreign_key_columns AS n WHERE n.constraint_object_id = f.object_id) = 1;

CREATE TABLE #Table (TableId int PRIMARY KEY, Name nvarchar(260) COLLATE DATABASE_DEFAULT, CompanySql nvarchar(max) COLLATE DATABASE_DEFAULT NULL, OwnerColumnId int NULL);
INSERT INTO #Table (TableId, Name, CompanySql)
SELECT t.object_id, SCHEMA_NAME(t.schema_id) + N'.' + t.name, CASE WHEN t.object_id = OBJECT_ID(N'core.Company') THEN N'{a}.Id' WHEN c.column_id IS NOT NULL THEN N'{a}.CompanyId' END
FROM sys.tables AS t LEFT JOIN sys.columns AS c ON c.object_id = t.object_id AND c.name = N'CompanyId';

-- Firma unui tabel fara CompanyId vine de la parinte: intai cel cu numele continut in al lui (SupplierInvoiceLine -> SupplierInvoice), apoi alta cheie
-- obligatorie din aceeasi schema, la urma o referinta obligatorie. Pe niveluri: repartizarea unei linii trece prin linie. O tabela al carei parinte
-- nu are inca firma asteapta nivelul urmator numai dupa nume, ca un parinte mai slab sa nu fie ales inaintea celui adevarat.
DECLARE @Level int = 1, @ByNameOnly bit = 1, @Found int = 1;
WHILE @Level <= 12
BEGIN
    WITH Parent AS (
        SELECT k.TableId, k.ColumnId, k.ColumnName, k.TargetColumn, p.Name AS ParentName, p.CompanySql,
               ROW_NUMBER() OVER (PARTITION BY k.TableId ORDER BY x.ByName DESC, CASE WHEN x.ByName = 1 THEN LEN(p.Name) END DESC,
                   CASE WHEN r.Name IS NULL THEN 0 ELSE 1 END, k.ColumnId) AS Position
        FROM #ForeignKey AS k
        JOIN #Table AS t ON t.TableId = k.TableId AND t.CompanySql IS NULL
        JOIN #Table AS p ON p.TableId = k.TargetId AND p.CompanySql IS NOT NULL
        LEFT JOIN #Kind AS r ON r.Name = p.Name
        CROSS APPLY (SELECT CASE WHEN LEFT(t.Name, LEN(p.Name)) = p.Name THEN 1 ELSE 0 END AS ByName) AS x
        WHERE k.IsNullable = 0 AND PARSENAME(p.Name, 2) = PARSENAME(t.Name, 2) AND (@ByNameOnly = 0 OR x.ByName = 1))
    UPDATE t
    SET OwnerColumnId = p.ColumnId,
        CompanySql = CONCAT(N'(SELECT ', REPLACE(p.CompanySql, N'{a}', CONCAT(N'p', @Level)), N' FROM ', QUOTENAME(PARSENAME(p.ParentName, 2)), N'.',
            QUOTENAME(PARSENAME(p.ParentName, 1)), N' AS p', @Level, N' WHERE p', @Level, N'.', QUOTENAME(p.TargetColumn), N' = {a}.', QUOTENAME(p.ColumnName), N')')
    FROM #Table AS t JOIN Parent AS p ON p.TableId = t.TableId AND p.Position = 1;
    SET @Found = @@ROWCOUNT;
    IF @Found = 0 AND @ByNameOnly = 0 BREAK;
    -- Dupa ce numele nu mai aduc nimic, un singur nivel dupa celelalte chei, apoi din nou dupa nume.
    SET @ByNameOnly = CASE WHEN @Found = 0 THEN 0 ELSE 1 END;
    SET @Level += 1;
END;

-- Coloanele de verificat; coloana prin care randul isi afla firma nu se compara cu ea insasi.
CREATE TABLE #Column (Id int IDENTITY PRIMARY KEY, TableId int, TableName nvarchar(260) COLLATE DATABASE_DEFAULT, ColumnName nvarchar(260) COLLATE DATABASE_DEFAULT,
    TargetName nvarchar(260) COLLATE DATABASE_DEFAULT, CompanySql nvarchar(max) COLLATE DATABASE_DEFAULT NULL, KeyColumn nvarchar(260) COLLATE DATABASE_DEFAULT NULL,
    DimensionType varchar(20) COLLATE DATABASE_DEFAULT NULL);
INSERT INTO #Column (TableId, TableName, ColumnName, TargetName, CompanySql, KeyColumn, DimensionType)
SELECT t.TableId, t.Name, c.name, x.TargetName, t.CompanySql, (SELECT k.name FROM sys.columns AS k WHERE k.object_id = t.TableId AND k.name = N'Id'),
       CASE WHEN x.TargetName <> N'core.DimensionValue' THEN NULL WHEN c.name LIKE N'%CostCenterId' THEN 'COST_CENTER' WHEN c.name LIKE N'%ProjectId' THEN 'PROJECT'
            WHEN c.name LIKE N'%WarehouseId' THEN 'WAREHOUSE' WHEN c.name LIKE N'%SiteId' THEN 'SITE' END
FROM #Table AS t
JOIN sys.columns AS c ON c.object_id = t.TableId AND TYPE_NAME(c.user_type_id) IN (N'int', N'bigint')
CROSS APPLY (SELECT TOP (1) v.TargetName
             FROM (SELECT p.Name AS TargetName, 1 AS Position FROM #ForeignKey AS k JOIN #Table AS p ON p.TableId = k.TargetId JOIN #Kind AS r ON r.Name = p.Name
                   WHERE k.TableId = c.object_id AND k.ColumnId = c.column_id
                   UNION ALL
                   SELECT r.Name, 2 FROM #Kind AS r WHERE c.name LIKE r.Suffix
                   UNION ALL
                   SELECT N'core.DimensionValue', 3 WHERE c.name LIKE N'%CostCenterId' OR c.name LIKE N'%ProjectId') AS v
             WHERE v.Position = 1 OR NOT EXISTS (SELECT 1 FROM sys.foreign_key_columns AS k WHERE k.parent_object_id = c.object_id AND k.parent_column_id = c.column_id)
             ORDER BY v.Position) AS x
WHERE OBJECT_ID(x.TargetName) IS NOT NULL AND (t.OwnerColumnId IS NULL OR t.OwnerColumnId <> c.column_id)
  AND t.Name <> N'core.User'; -- utilizatorul nu tine de o firma

CREATE TABLE #Finding (TableName nvarchar(260) COLLATE DATABASE_DEFAULT, ColumnName nvarchar(260) COLLATE DATABASE_DEFAULT, RowKey nvarchar(40) COLLATE DATABASE_DEFAULT NULL,
    RowCompanyId int, ReferenceId bigint, ReferenceCompanyId int NULL, Problem nvarchar(60) COLLATE DATABASE_DEFAULT);

DECLARE @Id int = 0, @Sql nvarchar(max);
WHILE 1 = 1
BEGIN
    SELECT TOP (1) @Id = c.Id, @Sql = CONCAT(N'
        INSERT INTO #Finding (TableName, ColumnName, RowKey, RowCompanyId, ReferenceId, ReferenceCompanyId, Problem)
        SELECT N', QUOTENAME(c.TableName, ''''), N', N', QUOTENAME(c.ColumnName, ''''), N', s.RowKey, s.RowCompanyId, s.ReferenceId, x.CompanyId,
               CASE WHEN x.Id IS NULL THEN N''Rândul nu există'' WHEN x.CompanyId <> s.RowCompanyId THEN N''Altă firmă'' ELSE N''Alt tip de dimensiune'' END
        FROM (SELECT ', CASE WHEN c.KeyColumn IS NULL THEN N'CAST(NULL AS nvarchar(40))' ELSE N'CAST(a.Id AS nvarchar(40))' END, N' AS RowKey, ',
            REPLACE(c.CompanySql, N'{a}', N'a'), N' AS RowCompanyId, a.', QUOTENAME(c.ColumnName), N' AS ReferenceId
              FROM ', QUOTENAME(PARSENAME(c.TableName, 2)), N'.', QUOTENAME(PARSENAME(c.TableName, 1)), N' AS a WHERE a.', QUOTENAME(c.ColumnName), N' IS NOT NULL) AS s
        LEFT JOIN ', c.TargetName, N' AS x ON x.Id = s.ReferenceId
        WHERE s.RowCompanyId IS NOT NULL AND (x.Id IS NULL OR x.CompanyId <> s.RowCompanyId',
            CASE WHEN c.DimensionType IS NOT NULL THEN CONCAT(N' OR x.DimensionType <> ''', c.DimensionType, N'''') END, N');')
    FROM #Column AS c WHERE c.Id > @Id AND c.CompanySql IS NOT NULL ORDER BY c.Id;
    IF @@ROWCOUNT = 0 BREAK;
    EXEC sys.sp_executesql @Sql;
END;

-- Sablonul notei recurente isi tine liniile in JSON: unul singur gresit opreste notele recurente ale firmei lui.
IF COL_LENGTH(N'fin.RecurringEntryTemplate', N'Lines') IS NOT NULL
    EXEC sys.sp_executesql N'
        INSERT INTO #Finding (TableName, ColumnName, RowKey, RowCompanyId, ReferenceId, ReferenceCompanyId, Problem)
        SELECT N''fin.RecurringEntryTemplate'', N''Lines.'' + v.Name, CAST(t.Id AS nvarchar(40)), t.CompanyId, v.Id, ISNULL(d.CompanyId, e.CompanyId),
               CASE WHEN d.Id IS NULL AND e.Id IS NULL THEN N''Rândul nu există'' WHEN ISNULL(d.CompanyId, e.CompanyId) <> t.CompanyId THEN N''Altă firmă''
                    ELSE N''Alt tip de dimensiune'' END
        FROM fin.RecurringEntryTemplate AS t
        CROSS APPLY OPENJSON(t.Lines) WITH (CostCenterId int ''$.costCenterId'', ProjectId int ''$.projectId'', WarehouseId int ''$.warehouseId'', SiteId int ''$.siteId'',
            EmployeeId int ''$.employeeId'') AS l
        CROSS APPLY (VALUES (N''costCenterId'', l.CostCenterId, ''COST_CENTER''), (N''projectId'', l.ProjectId, ''PROJECT''),
            (N''warehouseId'', l.WarehouseId, ''WAREHOUSE''), (N''siteId'', l.SiteId, ''SITE''), (N''employeeId'', l.EmployeeId, NULL)) AS v (Name, Id, DimensionType)
        LEFT JOIN core.DimensionValue AS d ON d.Id = v.Id AND v.DimensionType IS NOT NULL
        LEFT JOIN core.Employee AS e ON e.Id = v.Id AND v.DimensionType IS NULL
        WHERE v.Id IS NOT NULL AND (ISNULL(d.CompanyId, e.CompanyId) IS NULL OR ISNULL(d.CompanyId, e.CompanyId) <> t.CompanyId
            OR d.DimensionType <> v.DimensionType);';

SELECT TableName AS Tabel, ColumnName AS Coloana, RowKey AS IdRand, RowCompanyId AS FirmaRandului, ReferenceId AS IdReferinta,
       ReferenceCompanyId AS FirmaReferintei, Problem AS Problema
FROM #Finding ORDER BY TableName, ColumnName, RowCompanyId, ReferenceId, RowKey;

SELECT TableName AS Tabel, ColumnName AS Coloana FROM #Column WHERE CompanySql IS NULL ORDER BY TableName, ColumnName;

DROP TABLE #Finding, #Column, #Table, #ForeignKey, #Kind;
