CREATE OR ALTER PROCEDURE sales.usp_MassInvoicing_Start
    @CompanyId    int,
    @UpTo         date,
    @Filters      nvarchar(1000),
    @AutoValidate bit = NULL,
    @IsAutomatic  bit,
    @Items        nvarchar(max),
    @UserId       int
AS
BEGIN
    -- Porneste rularea facturarii in masa (02.03, V5 3.5): filtrele, validarea automata (implicit setarea firmei MassInvoicingAutoValidate) si facturile
    -- propuse, in ordine. Intoarce rularea si propunerile (Id-urile, in ordine).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    BEGIN TRANSACTION;
    DECLARE @Auto bit = ISNULL(@AutoValidate, ISNULL((SELECT MassInvoicingAutoValidate FROM sales.SalesSettings WHERE CompanyId = @CompanyId), 1));
    INSERT INTO sales.MassInvoicingRun (CompanyId, UpToDate, Filters, AutoValidate, IsAutomatic, StartedBy)
    VALUES (@CompanyId, @UpTo, @Filters, @Auto, @IsAutomatic, @UserId);
    DECLARE @RunId bigint = SCOPE_IDENTITY();
    INSERT INTO sales.MassInvoicingRunItem (RunId, Seq, GroupKey, PartnerId, CurrencyCode, NoteIds, NoteCount, Amount)
    SELECT @RunId, j.Seq, j.GroupKey, j.PartnerId, j.CurrencyCode, j.NoteIds, j.NoteCount, j.Amount
    FROM OPENJSON(@Items) WITH (Seq int, GroupKey nvarchar(200), PartnerId int, CurrencyCode char(3), NoteIds nvarchar(max) AS JSON, NoteCount int,
        Amount decimal(19,4)) AS j;
    COMMIT;
    SELECT @RunId AS RunId;
    SELECT Id FROM sales.MassInvoicingRunItem WHERE RunId = @RunId ORDER BY Seq;
END;
