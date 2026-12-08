-- 02.15 Mijloace fixe, M1.3: listele trimise la salvarea grupei (regimurile si profilurile permise pe regim), SP-08.

CREATE TYPE fa.AssetGroupBookList AS TABLE (
    BookCode               varchar(4)  NOT NULL PRIMARY KEY,
    DepreciationProfileId  int         NOT NULL,
    DefaultLifeMonths      smallint    NULL,
    StartConvention        tinyint     NULL
);

CREATE TYPE fa.AssetGroupAllowedProfileList AS TABLE (
    BookCode               varchar(4)  NOT NULL,
    DepreciationProfileId  int         NOT NULL,
    PRIMARY KEY (BookCode, DepreciationProfileId)
);
