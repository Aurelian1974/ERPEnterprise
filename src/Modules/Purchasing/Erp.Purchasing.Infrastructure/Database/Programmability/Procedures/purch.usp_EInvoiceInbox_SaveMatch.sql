CREATE OR ALTER PROCEDURE purch.usp_EInvoiceInbox_SaveMatch
    @CompanyId int,
    @Id        bigint,
    @PartnerId int = NULL,
    @Status    tinyint,
    @Lines     nvarchar(max),
    @ActorId   int
AS
BEGIN
    -- Rezultatul potrivirii unui element (02.04, A5 4.1 pasii 2–4): furnizorul gasit, pe fiecare linie varianta, UM-ul, pasul, increderea si sursa propusa, starea
    -- (1 Nou, 2 Potrivit partial, 3 Gata). @Lines = JSON {LineId, ItemVariantId, UomId, MatchStep, Confidence, SourceLineType, SourceDocumentId, SourceLineId,
    -- CostCenterId, ProjectId}; ultimele doua sunt ale regulii pe denumire (R312) si trebuie sa fie ale firmei (53015). Confidence: 0 fara potrivire (si cand lipseste),
    -- 1 probabila, de confirmat, 2 sigura. SP-07, exceptie: @Lines e JSON, ca la celelalte liste structurate; forma lor se hotaraste la R201.
    -- Elementul inregistrat (4), ignorat (8) sau respins (9) nu se mai potriveste (53403); lipsa: 53017.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Current tinyint = (SELECT [Status] FROM purch.EInvoiceInboxItem WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId);
    IF @Current IS NULL
        THROW 53017, N'Elementul din inbox nu există.', 1;
    IF @Current NOT IN (1, 2, 3) OR @Status NOT IN (1, 2, 3)
        THROW 53403, N'Elementul din inbox a fost deja înregistrat, ignorat sau respins.', 1;

    IF EXISTS (SELECT 1 FROM OPENJSON(@Lines) WITH (CostCenterId int, ProjectId int) AS l
               CROSS APPLY (VALUES (l.CostCenterId, 'COST_CENTER'), (l.ProjectId, 'PROJECT')) AS x (Id, DimensionType)
               WHERE x.Id IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DimensionValue AS d
                   WHERE d.Id = x.Id AND d.CompanyId = @CompanyId AND d.DimensionType = x.DimensionType))
        THROW 53015, N'Centrul de cost sau proiectul liniei nu există în firmă.', 1;

    UPDATE l
    SET ItemVariantId = x.ItemVariantId, UomId = x.UomId, MatchStep = x.MatchStep, Confidence = ISNULL(x.Confidence, 0), SourceLineType = x.SourceLineType,
        SourceDocumentId = x.SourceDocumentId, SourceLineId = x.SourceLineId, CostCenterId = x.CostCenterId, ProjectId = x.ProjectId
    FROM purch.EInvoiceInboxLine AS l
    JOIN OPENJSON(@Lines) WITH (LineId bigint, ItemVariantId int, UomId int, MatchStep tinyint, Confidence tinyint, SourceLineType varchar(40), SourceDocumentId bigint,
        SourceLineId bigint, CostCenterId int, ProjectId int) AS x ON x.LineId = l.Id
    WHERE l.ItemId = @Id;

    UPDATE purch.EInvoiceInboxItem SET PartnerId = @PartnerId, [Status] = @Status, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;
END;
