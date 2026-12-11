-- Tipurile de documente ale Mijloacelor fixe (02.15 M1 3.1; Nucleu 4.2): codul „FixedAssets.” + tipul din specificatie, acelasi in core.NumberSeries,
-- core.TransactionType, core.DocumentLink si AccountingPayload. Toate seriile modulului sunt interne. MERGE pe Code (MIG-06).
SET NOCOUNT ON;
SET XACT_ABORT ON;

MERGE core.DocumentType AS target
USING (VALUES
    (N'FixedAssets.AssetIntake',            N'Intrare de mijloc fix'),
    (N'FixedAssets.ConstructionInProgress', N'Investiție în curs'),
    -- Costul adăugat la investiție (INC-FF, INC-BC; precizare M2.5): destinația legăturilor CIP_IN, fără serie proprie.
    (N'FixedAssets.ConstructionCost',       N'Cost adăugat la investiția în curs'),
    (N'FixedAssets.AssetCommissioning',     N'Proces-verbal de recepție și punere în funcțiune'),
    (N'FixedAssets.DepreciationRun',        N'Fișa de amortizare lunară'),
    (N'FixedAssets.AssetTransfer',          N'Bon de mișcare a mijloacelor fixe'),
    -- Repartizarea soldurilor pe analiticele de loc și gestiune (M4.1c), fără serie proprie: referința notei e REP-<Id>.
    (N'FixedAssets.AnalyticAllocation',     N'Repartizarea soldurilor mijloacelor fixe pe analitice'),
    (N'FixedAssets.AssetValueChange',       N'Modificare de valoare a mijlocului fix'),
    (N'FixedAssets.AssetConservation',      N'Conservare și repunere în funcțiune'),
    (N'FixedAssets.AssetRestructure',       N'Compunere și descompunere de mijloace fixe'),
    (N'FixedAssets.AssetDisposal',          N'Ieșire de mijloc fix'),
    (N'FixedAssets.InUseIssue',             N'Dare în folosință a obiectelor de inventar'),
    (N'FixedAssets.InUseTransfer',          N'Transfer de obiecte de inventar în folosință'),
    (N'FixedAssets.InUseReturn',            N'Restituire de obiecte de inventar în magazie'),
    (N'FixedAssets.InUseWriteOff',          N'Casare de obiecte de inventar în folosință'),
    (N'FixedAssets.AssetCount',             N'Inventariere a mijloacelor fixe și a obiectelor în folosință'),
    -- Predarea la plecarea angajatului (M6 3.5, pasul M6.6), seria PLP.
    (N'FixedAssets.EmployeeHandover',       N'Predare a bunurilor la plecarea angajatului'),
    -- Bunurile tertilor (M6 3.6, pasul M6.7), fara serie: referinta notei e numarul de inventar sau BT-<Id>.
    (N'FixedAssets.ThirdPartyAsset',        N'Bun al terților în evidență')
) AS source (Code, Name)
ON target.Code = source.Code
WHEN MATCHED AND target.Name <> source.Name THEN
    UPDATE SET Name = source.Name, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = 1
WHEN NOT MATCHED BY TARGET THEN
    INSERT (Code, ModuleCode, Name, IsFiscalDefault, CreatedBy)
    VALUES (source.Code, N'FixedAssets', source.Name, 0, 1);
