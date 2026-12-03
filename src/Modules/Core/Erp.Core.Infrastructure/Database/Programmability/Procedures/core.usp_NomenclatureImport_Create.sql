CREATE OR ALTER PROCEDURE core.usp_NomenclatureImport_Create
    @Year          smallint,
    @SourceKind    tinyint,
    @FileName      nvarchar(260),
    @Nomenclatures varchar(100),
    @Lines         core.NomenclatureImportLineList READONLY,
    @UserId        int
AS
BEGIN
    -- Lotul analizei (02.04 A6 3.7 pasul 2): doar propunerile; un lot nou abandoneaza loturile neaplicate ale acelorasi nomenclatoare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    BEGIN TRANSACTION;

    UPDATE core.NomenclatureImportBatch SET Status = 9 WHERE Status = 1 AND Nomenclatures = @Nomenclatures;

    INSERT INTO core.NomenclatureImportBatch ([Year], SourceKind, FileName, Nomenclatures, CreatedBy)
    VALUES (@Year, @SourceKind, @FileName, @Nomenclatures, @UserId);
    DECLARE @BatchId int = SCOPE_IDENTITY();

    INSERT INTO core.NomenclatureImportLine (BatchId, Nomenclature, ChangeKind, [Key], Code, Kind, ParentKey, DashLevel, SortOrder, OldNameRo, NewNameRo,
        NewNameEn, OldSupplementaryUom, NewSupplementaryUom, OldParentKey, Replacements, ReplacementCode)
    SELECT @BatchId, Nomenclature, ChangeKind, [Key], Code, Kind, ParentKey, DashLevel, SortOrder, OldNameRo, NewNameRo, NewNameEn, OldSupplementaryUom,
           NewSupplementaryUom, OldParentKey, Replacements, ReplacementCode
    FROM @Lines;

    COMMIT;

    SELECT @BatchId;
END;
