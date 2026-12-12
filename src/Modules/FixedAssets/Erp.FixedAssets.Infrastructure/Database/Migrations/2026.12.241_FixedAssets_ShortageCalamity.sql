-- Lipsa din calamitate sau forta majora (02.15 M5.6, raspunsul 7 al expertului contabil, plan 5.1): indicatorul pe tratamentul neimputabil al fisei.
-- Valoarea fiscala ramasa a lipsei e deductibila (si rezerva TAX ramasa impozabila) la lipsa imputata, la cea acoperita de asigurare si la cea
-- neimputabila din calamitate sau forta majora. Tipul tratamentelor primeste coloana; procedura de salvare se recreeaza din Programmability.
ALTER TABLE fa.AssetDisposalCharge ADD IsCalamity bit NOT NULL CONSTRAINT DF_AssetDisposalCharge_IsCalamity DEFAULT (0);
GO

ALTER TABLE fa.AssetDisposalCharge ADD CONSTRAINT CK_AssetDisposalCharge_Calamity CHECK (IsCalamity = 0 OR Treatment = 2);
GO

DROP PROCEDURE IF EXISTS fa.usp_AssetDisposal_Save;
DROP TYPE fa.AssetDisposalChargeList;
GO

CREATE TYPE fa.AssetDisposalChargeList AS TABLE (
    AssetId       bigint          NOT NULL PRIMARY KEY,
    Treatment     tinyint         NOT NULL,
    EmployeeId    int             NULL,
    PartnerId     int             NULL,
    Amount        decimal(19,2)   NULL,
    DueDate       date            NULL,
    DecisionRef   nvarchar(100)   NULL,
    IsCalamity    bit             NOT NULL
);
GO
