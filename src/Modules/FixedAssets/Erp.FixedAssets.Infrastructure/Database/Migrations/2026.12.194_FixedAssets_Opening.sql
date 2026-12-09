-- 02.15 M2.6 Preluarea initiala (M2 3.8): fisele existente la implementare intra prin ciorne MFI-INI importate din Excel, cu numarul de inventar pastrat
-- (rezervat pe fisa-ciorna, 65104), data intrarii si data PIF de la client, valorile pe fiecare regim (valoarea de intrare poate diferi intre contabil
-- si fiscal), amortizarea anterioara, deprecierea si rezerva din reevaluare. Validarea pune fisele direct in functiune (fara PIF-MFI) si nu face nota.

-- Datele clientului pe linia intrarii (doar la MFI-INI): data intrarii in patrimoniu si data punerii in functiune.
ALTER TABLE fa.AssetIntakeLine ADD
    OpeningIntakeDate         date  NULL,
    OpeningCommissioningDate  date  NULL;
GO
ALTER TABLE fa.AssetIntakeLine ADD CONSTRAINT CK_AssetIntakeLine_OpeningDates
    CHECK (OpeningCommissioningDate IS NULL OR (OpeningIntakeDate IS NOT NULL AND OpeningCommissioningDate >= OpeningIntakeDate));
GO

-- Valorile de preluare pe regim: valoarea de intrare a regimului (NULL = valoarea liniei), deprecierea si rezerva din reevaluare (regimul contabil).
ALTER TABLE fa.AssetBook ADD
    OpeningGrossValue          decimal(19,4)  NULL,
    OpeningImpairment          decimal(19,4)  NOT NULL CONSTRAINT DF_AssetBook_OpeningImpairment DEFAULT (0),
    OpeningRevaluationReserve  decimal(19,4)  NOT NULL CONSTRAINT DF_AssetBook_OpeningReserve DEFAULT (0);
GO
ALTER TABLE fa.AssetBook ADD CONSTRAINT CK_AssetBook_Opening
    CHECK ((OpeningGrossValue IS NULL OR OpeningGrossValue >= 0) AND OpeningImpairment >= 0 AND OpeningRevaluationReserve >= 0);
GO

-- Tipurile de tabel ale fa.usp_AssetOpening_Import (SP-05): numarul si datele fiecarei linii, valorile fiecarui regim.
CREATE TYPE fa.AssetOpeningLineList AS TABLE (
    LineNumber         smallint      NOT NULL PRIMARY KEY,
    InventoryNumber    nvarchar(30)  NOT NULL,
    IntakeDate         date          NOT NULL,
    CommissioningDate  date          NOT NULL
);
GO

CREATE TYPE fa.AssetOpeningBookList AS TABLE (
    LineNumber          smallint       NOT NULL,
    BookCode            varchar(4)     NOT NULL,
    GrossValue          decimal(19,4)  NOT NULL,
    Impairment          decimal(19,4)  NOT NULL,
    RevaluationReserve  decimal(19,4)  NOT NULL,
    PRIMARY KEY (LineNumber, BookCode)
);
GO
