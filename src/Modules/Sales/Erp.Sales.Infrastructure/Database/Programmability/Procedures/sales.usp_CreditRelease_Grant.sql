CREATE OR ALTER PROCEDURE sales.usp_CreditRelease_Grant
    @CompanyId    int,
    @PartnerId    int,
    @DocumentType varchar(50) = NULL,
    @DocumentId   bigint = NULL,
    @DocumentRef  nvarchar(50) = NULL,
    @Amount       decimal(19,4),
    @ValidUntil   datetime2(0),
    @ReasonCodeId int,
    @Note         nvarchar(500) = NULL,
    @ActorId      int
AS
BEGIN
    -- O deblocare unica a creditului (02.03, V1 4.3), pe un document sau pe client, pentru o suma si un termen. Clientul exista si e client (52018,
    -- 52001); motivul e un motiv activ de deblocare (tipul 5), cu nota cand o cere (52013); suma pozitiva, documentul complet (52019).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @IsCustomer bit = (SELECT IsCustomer FROM core.Partner WHERE Id = @PartnerId);
    IF @IsCustomer IS NULL
        THROW 52018, N'Clientul nu există.', 1;
    IF @IsCustomer = 0
        THROW 52001, N'Partenerul nu are rolul de client.', 1;

    IF @Amount <= 0 OR (@DocumentType IS NULL AND @DocumentId IS NOT NULL) OR (@DocumentType IS NOT NULL AND @DocumentId IS NULL)
        THROW 52019, N'Suma deblocării este pozitivă, iar documentul are tipul și identificatorul.', 1;

    DECLARE @RequiresNote bit = (SELECT RequiresNote FROM sales.ReasonCode WHERE Id = @ReasonCodeId AND Kind = 5 AND IsActive = 1);
    IF @RequiresNote IS NULL
        THROW 52013, N'Alegeți un motiv de deblocare activ.', 1;
    IF @RequiresNote = 1 AND NULLIF(LTRIM(RTRIM(@Note)), N'') IS NULL
        THROW 52013, N'Motivul ales cere o notă.', 1;

    INSERT INTO sales.CreditRelease (CompanyId, PartnerId, DocumentType, DocumentId, DocumentRef, Amount, ValidUntil, ReasonCodeId, Note, GrantedBy)
    VALUES (@CompanyId, @PartnerId, @DocumentType, @DocumentId, @DocumentRef, @Amount, @ValidUntil, @ReasonCodeId, NULLIF(LTRIM(RTRIM(@Note)), N''), @ActorId);

    SELECT CAST(SCOPE_IDENTITY() AS bigint) AS Id;
END;
