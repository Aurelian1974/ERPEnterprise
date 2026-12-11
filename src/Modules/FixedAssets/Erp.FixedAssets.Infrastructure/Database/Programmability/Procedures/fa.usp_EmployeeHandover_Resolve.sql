CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_Resolve
    @CompanyId     int,
    @UserId        int,
    @Id            bigint,
    @ItemId        bigint,
    @Resolution    tinyint = NULL,
    @DocumentType  varchar(60) = NULL,
    @DocumentId    bigint = NULL,
    @RowVersion    binary(8)
AS
BEGIN
    -- Rezolvarea unei pozitii a predarii (02.15 M6 3.5; pasul M6.6): felul si documentul care o face; fara document, doar felul ales (documentul se leaga
    -- dupa ce e creat); fara fel, rezolvarea se sterge. Documentul trebuie sa contina pozitia si sa se potriveasca felului: mijlocul fix cu bonul de
    -- miscare (1-3), lipsa IMF-LIP (4) sau casarea IMF-CAS (5); obiectul de inventar cu transferul (1, 3), restituirea (2), lipsa (4) sau casarea (5).
    -- 65763 predarea nu e deschisa, 65762 documentul nu se potriveste (anulat, stornat, fara pozitie sau alt fel), 65016 versiunea. Pasul M7.7b: bunul
    -- tertilor se rezolva fara document: predat succesorului (cere succesorul), restituit proprietarului sau ramas pe locatie; lipsa si casarea nu
    -- se aplica (65762).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Status tinyint, @Current binary(8), @SuccessorId int;
    SELECT @Status = Status, @Current = RowVersion, @SuccessorId = SuccessorEmployeeId
    FROM fa.EmployeeHandover WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;
    IF @Status IS NULL
        THROW 65015, N'Predarea la plecare nu există în firma curentă.', 1;
    IF @Status <> 1
        THROW 65763, N'Predarea la plecare nu mai este deschisă.', 1;
    IF @Current <> @RowVersion
        THROW 65016, N'Predarea la plecare a fost modificată între timp de alt utilizator; reîncărcați documentul.', 1;

    DECLARE @AssetId bigint, @RecordId bigint, @ThirdPartyId bigint;
    SELECT @AssetId = AssetId, @RecordId = InUseRecordId, @ThirdPartyId = ThirdPartyAssetId
    FROM fa.EmployeeHandoverItem WHERE Id = @ItemId AND EmployeeHandoverId = @Id;
    IF @AssetId IS NULL AND @RecordId IS NULL AND @ThirdPartyId IS NULL
        THROW 65762, N'Poziția nu este pe această predare.', 1;
    IF @ThirdPartyId IS NOT NULL AND (@DocumentId IS NOT NULL OR @Resolution IN (4, 5))
        THROW 65762, N'Bunul terților se predă succesorului, se restituie proprietarului sau rămâne pe locație, fără document de lipsă sau casare.', 1;
    IF @ThirdPartyId IS NOT NULL AND @Resolution = 1 AND @SuccessorId IS NULL
        THROW 65762, N'Predarea nu are succesor: bunul terților nu i se poate preda.', 1;

    IF @DocumentId IS NOT NULL AND NOT (
        (@AssetId IS NOT NULL AND @DocumentType = 'FixedAssets.AssetTransfer' AND @Resolution IN (1, 2, 3)
            AND EXISTS (SELECT 1 FROM fa.AssetTransfer AS d JOIN fa.AssetTransferLine AS l ON l.AssetTransferId = d.Id
                        WHERE d.Id = @DocumentId AND d.CompanyId = @CompanyId AND d.Status IN (1, 3) AND l.AssetId = @AssetId))
        OR (@AssetId IS NOT NULL AND @DocumentType = 'FixedAssets.AssetDisposal' AND @Resolution IN (4, 5)
            AND EXISTS (SELECT 1 FROM fa.AssetDisposal AS d JOIN fa.AssetDisposalLine AS l ON l.AssetDisposalId = d.Id
                        JOIN core.TransactionType AS t ON t.Id = d.TransactionTypeId
                        WHERE d.Id = @DocumentId AND d.CompanyId = @CompanyId AND d.Status IN (1, 3) AND l.AssetId = @AssetId
                          AND t.Behavior = CASE @Resolution WHEN 4 THEN 'Disposal.CountShortage' ELSE 'Disposal.Scrap' END))
        OR (@RecordId IS NOT NULL AND @DocumentType IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff')
            AND EXISTS (SELECT 1 FROM fa.InUseOperation AS d JOIN fa.InUseOperationLine AS l ON l.OperationId = d.Id
                        WHERE d.Id = @DocumentId AND d.CompanyId = @CompanyId AND d.Status IN (1, 3) AND l.InUseRecordId = @RecordId
                          AND d.Kind = CASE @Resolution WHEN 1 THEN 1 WHEN 3 THEN 1 WHEN 2 THEN 2 WHEN 4 THEN 4 ELSE 3 END)))
        THROW 65762, N'Documentul ales nu conține poziția, nu se potrivește rezolvării sau este anulat ori stornat.', 1;

    UPDATE fa.EmployeeHandoverItem
    SET Resolution = @Resolution,
        ResolutionDocumentType = CASE WHEN @Resolution IS NULL OR @DocumentId IS NULL THEN NULL ELSE @DocumentType END,
        ResolutionDocumentId = CASE WHEN @Resolution IS NULL THEN NULL ELSE @DocumentId END
    WHERE Id = @ItemId;

    UPDATE fa.EmployeeHandover SET ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId WHERE Id = @Id;
    SELECT RowVersion FROM fa.EmployeeHandover WHERE Id = @Id;
END;
