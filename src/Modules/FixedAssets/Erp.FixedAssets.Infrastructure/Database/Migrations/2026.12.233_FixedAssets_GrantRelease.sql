-- 02.15 M3 3.2, M5 3.2, pasul M7.8: reluarea la venituri a donatiilor si a plusurilor de inventar de natura imobilizarilor (OMFP 1802/2014 pct. 394
-- alin. (3) si functiunea contului 475): soldul 4753/4754 al fisei trece pe 7584 „Venituri din subventii pentru investitii” pe masura amortizarii BOOK
-- (liniile AML GRANT_RELEASE) si, la scoaterea din evidenta, restul (AssetDisposalLineBook.GrantRelease, pe regimul BOOK).

ALTER TABLE fa.DepreciationRunLine DROP CONSTRAINT CK_DepreciationRunLine_Kind;
ALTER TABLE fa.DepreciationRunLine ADD CONSTRAINT CK_DepreciationRunLine_Kind
    CHECK (LineKind IN ('REGULAR', 'CATCH_UP', 'SURPLUS_TRANSFER', 'GRANT_RELEASE'));
GO

ALTER TABLE fa.AssetDisposalLineBook ADD GrantRelease decimal(19,4) NOT NULL CONSTRAINT DF_AssetDisposalLineBook_Grant DEFAULT (0)
    CONSTRAINT CK_AssetDisposalLineBook_Grant CHECK (GrantRelease >= 0);
GO
