-- Istoricul nomenclaturii combinate (02.04 A6 3.6; NUCLEU, decizia D4; PLAN-NUCLEU N1.5): core.CnCode ramane starea curenta (arborele,
-- cautarea), iar core.CnCodeHistory pastreaza perioadele fiecarei chei, cu denumirile si UM suplimentara din perioada. Importul anual
-- inchide si deschide versiuni fara sa stearga perioadele vechi; validitatea la o data (DVI, Intrastat) se citeste din istoric.
CREATE TABLE core.CnCodeHistory (
    Id               int IDENTITY(1,1) NOT NULL CONSTRAINT PK_CnCodeHistory PRIMARY KEY,
    [Key]            varchar(16)       NOT NULL CONSTRAINT FK_CnCodeHistory_CnCode REFERENCES core.CnCode ([Key]),
    Code             varchar(10)       NULL,
    Kind             tinyint           NOT NULL,
    NameRo           nvarchar(1000)    NOT NULL,
    NameEn           nvarchar(1000)    NOT NULL,
    SupplementaryUom nvarchar(20)      NULL,
    ValidFrom        date              NOT NULL,
    ValidTo          date              NULL,
    SourceVersion    smallint          NOT NULL,
    CreatedAt        datetime2(3)      NOT NULL CONSTRAINT DF_CnCodeHistory_CreatedAt DEFAULT (sysutcdatetime()),
    CONSTRAINT CK_CnCodeHistory_Validity CHECK (ValidTo IS NULL OR ValidTo >= DATEADD(day, -1, ValidFrom))
);
CREATE UNIQUE INDEX UX_CnCodeHistory_Key ON core.CnCodeHistory ([Key], ValidFrom);
CREATE INDEX IX_CnCodeHistory_Code ON core.CnCodeHistory (Code, ValidFrom) INCLUDE (ValidTo, Kind) WHERE Code IS NOT NULL;
GO

-- O versiune pentru fiecare cod existent; pe o instalare noua tabela de coduri e goala aici, iar seed-ul 43_CnCode_History.sql o completeaza.
INSERT INTO core.CnCodeHistory ([Key], Code, Kind, NameRo, NameEn, SupplementaryUom, ValidFrom, ValidTo, SourceVersion)
SELECT [Key], Code, Kind, NameRo, NameEn, SupplementaryUom, ValidFrom, ValidTo, SourceVersion
FROM core.CnCode;

-- Parintii lipsa (nu ar trebui sa existe: importul aduce si gruparile) devin radacini, ca nodul sa ramana vizibil, apoi cheia straina.
UPDATE c SET ParentKey = NULL
FROM core.CnCode AS c
WHERE c.ParentKey IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.CnCode AS p WHERE p.[Key] = c.ParentKey);

ALTER TABLE core.CnCode ADD CONSTRAINT FK_CnCode_Parent FOREIGN KEY (ParentKey) REFERENCES core.CnCode ([Key]);
GO
