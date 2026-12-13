-- Plan 5.3, punctul 1 (D1, partea de retinere): temeiul retinerii din salariu la predarea la plecare (1 acordul scris al angajatului, atasat;
-- 2 titlul executoriu, atasat; 3 fara retinere din salariu) si suma de retinut, plafonata la acord la 5 salarii minime brute (Codul muncii art. 254
-- alin. (4)); salariul minim brut pe tara, versionat pe data (ca pragul de capitalizare), din care se calculeaza plafonul.
ALTER TABLE fa.EmployeeHandover ADD
    WithholdingBasis   tinyint        NULL CONSTRAINT CK_EmployeeHandover_WithholdingBasis CHECK (WithholdingBasis IN (1, 2, 3)),
    WithholdingAmount  decimal(19,2)  NULL CONSTRAINT CK_EmployeeHandover_WithholdingAmount CHECK (WithholdingAmount >= 0);
GO

CREATE TABLE fa.MinimumGrossWage (
    Id              int IDENTITY(1,1) NOT NULL CONSTRAINT PK_MinimumGrossWage PRIMARY KEY,
    CompanyId       int               NOT NULL CONSTRAINT FK_MinimumGrossWage_Company REFERENCES core.Company(Id),
    ValidFrom       date              NOT NULL,
    Amount          decimal(19,2)     NOT NULL CONSTRAINT CK_MinimumGrossWage_Amount CHECK (Amount > 0),
    LegalReference  nvarchar(200)     NOT NULL,
    CreatedAt       datetime2(3)      NOT NULL CONSTRAINT DF_MinimumGrossWage_CreatedAt DEFAULT (SYSUTCDATETIME()),
    CreatedBy       int               NOT NULL
);
GO
CREATE UNIQUE INDEX UX_MinimumGrossWage_Company_ValidFrom ON fa.MinimumGrossWage (CompanyId, ValidFrom);
GO
