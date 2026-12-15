CREATE OR ALTER PROCEDURE fin.usp_PostingModel_Create
    @EventType    varchar(80),
    @Name         nvarchar(200),
    @JournalCode  nvarchar(10),
    @UserId       int
AS
BEGIN
    -- SP-25, exceptie: administrare la nivelul instalarii sau al grupului (firme, utilizatori, plan alternativ): lucreaza peste firme prin definitie.
    -- Un model nou, creat de utilizator, pentru un tip de eveniment fara model (C2 3.2: un model pe tip de eveniment, 51856), in unul din
    -- jurnalele livrate active (modelele sunt comune instalarii, 51857). Variantele si liniile se adauga apoi cu fin.usp_PostingModelVariant_Create.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @JournalId int = (SELECT Id FROM fin.Journal WHERE CompanyId IS NULL AND CodeKey = UPPER(@JournalCode) AND IsActive = 1);
    IF @JournalId IS NULL
        THROW 51857, N'Jurnalul ales nu există sau nu e activ.', 1;

    IF EXISTS (SELECT 1 FROM fin.PostingModel WITH (UPDLOCK, HOLDLOCK) WHERE EventType = @EventType)
        THROW 51856, N'Tipul de eveniment are deja un model de contare; adăugați o variantă modelului existent.', 1;

    INSERT INTO fin.PostingModel (EventType, Name, JournalId, IsSystem, CreatedBy)
    VALUES (@EventType, @Name, @JournalId, 0, @UserId);

    SELECT CAST(SCOPE_IDENTITY() AS int);
END;
