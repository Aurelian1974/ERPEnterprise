CREATE OR ALTER FUNCTION core.fn_SecondaryEstablishmentStatus
(
    @AtDate date
)
RETURNS TABLE
AS
RETURN
    -- Statutul fiscal al sucursalelor si punctelor de lucru active (02.01, 3.1.1), calculat, nu stocat. Datele manuale: numarul de
    -- salariati si sediul desemnat. Pragul de salariati e regula din core.SecondaryEstablishmentRule valabila la @AtDate.
    --  Status: 1 sucursala, CUI propriu            2 fara CIF (sub prag)            3 pe CIF-ul firmei (aceeasi UAT cu domiciliul fiscal)
    --          4 pe CIF-ul sucursalei-parinte      5 CIF propriu (singurul din UAT) 6 sediu desemnat, CIF propriu
    --          7 pe CIF-ul sediului desemnat       8 lipseste sediul desemnat       9 de clarificat   10 UAT nedeterminat
    -- CifBranchId = sediul al carui CIF se foloseste (NULL = CIF-ul firmei sau fara CIF).
    -- Punctul de lucru al unei sucursale se evalueaza de doua ori: fata de domiciliul fiscal al firmei (varianta A) si fata de
    -- UAT-ul sucursalei (varianta B). Legea nu lamureste care se aplica; daca rezultatele difera, statusul e 9 (de clarificat).
    -- In grupul „mai multe sedii cu salariati in aceeasi UAT” intra punctele de lucru ale firmei cu salariati peste prag din acea UAT,
    -- in afara UAT-ului lor de referinta. IsNewObligation: CIF propriu numai din regula curenta (sub pragul regulii anterioare).
    WITH CurrentRule AS (
        SELECT TOP (1) r.ValidFrom, r.MinEmployees
        FROM core.SecondaryEstablishmentRule AS r
        WHERE r.ValidFrom <= @AtDate
        ORDER BY r.ValidFrom DESC
    ),
    Rules AS (
        SELECT cr.ValidFrom, cr.MinEmployees,
               (SELECT TOP (1) p.MinEmployees FROM core.SecondaryEstablishmentRule AS p WHERE p.ValidFrom < cr.ValidFrom ORDER BY p.ValidFrom DESC)
                   AS PreviousMinEmployees
        FROM CurrentRule AS cr
    ),
    B AS (
        SELECT b.Id, b.CompanyId, b.BranchKind, b.ParentBranchId, b.EmployeeCount, b.IsDesignatedSeat,
               bu.UatSirutaCode AS Uat,
               cu.UatSirutaCode AS CompanyUat,
               CASE WHEN b.ParentBranchId IS NULL THEN cu.UatSirutaCode ELSE pu.UatSirutaCode END AS ParentUat,
               CASE WHEN b.BranchKind = 2 AND b.EmployeeCount >= ISNULL(r.MinEmployees, 32767) THEN 1 ELSE 0 END AS Pays,
               CASE WHEN b.EmployeeCount < ISNULL(r.PreviousMinEmployees, 0) THEN r.ValidFrom END AS NewSince
        FROM core.Branch AS b
        JOIN core.Company AS c ON c.Id = b.CompanyId
        LEFT JOIN core.Branch AS p ON p.Id = b.ParentBranchId
        OUTER APPLY core.fn_CityUat(b.CitySirutaCode) AS bu
        OUTER APPLY core.fn_CityUat(c.CitySirutaCode) AS cu
        OUTER APPLY core.fn_CityUat(p.CitySirutaCode) AS pu
        OUTER APPLY (SELECT ValidFrom, MinEmployees, PreviousMinEmployees FROM Rules) AS r
        WHERE b.IsActive = 1
    ),
    GroupA AS (
        SELECT CompanyId, Uat, COUNT(*) AS Members, MIN(CASE WHEN IsDesignatedSeat = 1 THEN Id END) AS DesignatedId
        FROM B
        WHERE Pays = 1 AND Uat IS NOT NULL AND CompanyUat IS NOT NULL AND Uat <> CompanyUat
        GROUP BY CompanyId, Uat
    ),
    GroupB AS (
        SELECT CompanyId, Uat, COUNT(*) AS Members, MIN(CASE WHEN IsDesignatedSeat = 1 THEN Id END) AS DesignatedId
        FROM B
        WHERE Pays = 1 AND Uat IS NOT NULL AND ParentUat IS NOT NULL AND Uat <> ParentUat
        GROUP BY CompanyId, Uat
    ),
    Variants AS (
        SELECT b.Id, b.CompanyId, b.BranchKind, b.ParentBranchId, b.Uat, b.NewSince,
               v.StatusA, CASE v.StatusA WHEN 5 THEN b.Id WHEN 6 THEN b.Id WHEN 7 THEN ga.DesignatedId END AS CifA,
               w.StatusB, CASE w.StatusB WHEN 4 THEN b.ParentBranchId WHEN 5 THEN b.Id WHEN 6 THEN b.Id WHEN 7 THEN gb.DesignatedId END AS CifB
        FROM B AS b
        LEFT JOIN GroupA AS ga ON ga.CompanyId = b.CompanyId AND ga.Uat = b.Uat
        LEFT JOIN GroupB AS gb ON gb.CompanyId = b.CompanyId AND gb.Uat = b.Uat
        CROSS APPLY (SELECT CASE
            WHEN b.Pays = 0 THEN 2
            WHEN b.Uat IS NULL OR b.CompanyUat IS NULL THEN 10
            WHEN b.Uat = b.CompanyUat THEN 3
            WHEN ga.Members = 1 THEN 5
            WHEN ga.DesignatedId = b.Id THEN 6
            WHEN ga.DesignatedId IS NOT NULL THEN 7
            ELSE 8 END AS StatusA) AS v
        CROSS APPLY (SELECT CASE
            WHEN b.Pays = 0 THEN 2
            WHEN b.Uat IS NULL OR b.ParentUat IS NULL THEN 10
            WHEN b.Uat = b.ParentUat THEN CASE WHEN b.ParentBranchId IS NULL THEN 3 ELSE 4 END
            WHEN gb.Members = 1 THEN 5
            WHEN gb.DesignatedId = b.Id THEN 6
            WHEN gb.DesignatedId IS NOT NULL THEN 7
            ELSE 8 END AS StatusB) AS w
        WHERE b.BranchKind = 2
    )
    SELECT b.Id AS BranchId, b.CompanyId, CAST(1 AS tinyint) AS Status, b.Id AS CifBranchId, b.Uat AS UatSirutaCode,
           CAST(NULL AS tinyint) AS CompanyVariantStatus, CAST(NULL AS tinyint) AS BranchVariantStatus, CAST(NULL AS date) AS NewSince
    FROM B AS b
    WHERE b.BranchKind = 1
    UNION ALL
    SELECT v.Id, v.CompanyId, CAST(f.Status AS tinyint),
           CASE WHEN f.Status IN (8, 9, 10) THEN NULL ELSE v.CifA END,
           v.Uat,
           CAST(CASE WHEN f.Status = 9 THEN v.StatusA END AS tinyint),
           CAST(CASE WHEN f.Status = 9 THEN v.StatusB END AS tinyint),
           CASE WHEN f.Status IN (5, 6) THEN v.NewSince END
    FROM Variants AS v
    CROSS APPLY (SELECT CASE
        WHEN v.ParentBranchId IS NULL THEN v.StatusA
        WHEN v.StatusA = 10 OR v.StatusB = 10 THEN 10
        WHEN v.StatusA = v.StatusB AND ISNULL(v.CifA, 0) = ISNULL(v.CifB, 0) THEN v.StatusA
        ELSE 9 END AS Status) AS f;
