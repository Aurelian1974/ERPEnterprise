-- 02.15 M6 Obiectele de inventar in folosinta, pasul M6.4 (M6 3.1, M5 3.7): trecerea mijlocului fix in obiecte de inventar (IMF-OB) si preluarea
-- initiala (OBF-INI). Fiecare fisa a iesirii IMF-OB primeste articolul obiect de inventar (fa.AssetDisposalInUseItem); la validare se creeaza darea
-- OBF-MF validata, legata de iesire (fa.AssetDisposal.InUseIssueId), stornata odata cu iesirea. Preluarea initiala nepotrivita cu soldul 8039 se
-- valideaza numai cu motivul (65790), pastrat pe dare.

CREATE TABLE fa.AssetDisposalInUseItem (
    AssetDisposalId  bigint  NOT NULL CONSTRAINT FK_AssetDisposalInUseItem_Disposal REFERENCES fa.AssetDisposal(Id),
    AssetId          bigint  NOT NULL CONSTRAINT FK_AssetDisposalInUseItem_Asset REFERENCES fa.Asset(Id),
    ItemId           int     NOT NULL CONSTRAINT FK_AssetDisposalInUseItem_Item REFERENCES core.Item(Id),
    CONSTRAINT PK_AssetDisposalInUseItem PRIMARY KEY (AssetDisposalId, AssetId)
);
CREATE INDEX IX_AssetDisposalInUseItem_Asset ON fa.AssetDisposalInUseItem (AssetId);
CREATE INDEX IX_AssetDisposalInUseItem_Item ON fa.AssetDisposalInUseItem (ItemId);
GO

ALTER TABLE fa.AssetDisposal ADD InUseIssueId bigint NULL CONSTRAINT FK_AssetDisposal_InUseIssue REFERENCES fa.InUseIssue(Id);
ALTER TABLE fa.InUseIssue ADD OpeningMismatchReason nvarchar(500) NULL;
GO

CREATE INDEX IX_AssetDisposal_InUseIssue ON fa.AssetDisposal (InUseIssueId) WHERE InUseIssueId IS NOT NULL;
GO
