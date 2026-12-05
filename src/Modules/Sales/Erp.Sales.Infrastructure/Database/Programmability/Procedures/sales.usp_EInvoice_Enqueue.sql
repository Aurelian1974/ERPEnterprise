CREATE OR ALTER PROCEDURE sales.usp_EInvoice_Enqueue
    @CompanyId int,
    @InvoiceId bigint,
    @Xml       nvarchar(max),
    @UserId    int
AS
BEGIN
    -- O incercare noua de incarcare (02.03, V5 3.7): XML-ul generat, cu numarul urmator; factura (validata) revine in „De trimis”. Factura deja validata de
    -- ANAF nu se retrimite (52551). Blocheaza factura, ca doua retrimiteri concurente sa nu ia acelasi numar de incercare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    DECLARE @Status tinyint, @EStatus tinyint;
    SELECT @Status = [Status], @EStatus = EInvoiceStatus FROM sales.SalesInvoice WITH (UPDLOCK, HOLDLOCK) WHERE Id = @InvoiceId AND CompanyId = @CompanyId;
    IF @Status IS NULL OR @Status NOT IN (3, 4, 8)
        THROW 52020, N'Factura nu există în firmă sau nu este validată.', 1;
    IF @EStatus = 3
        THROW 52551, N'Factura este deja validată de ANAF; nu se mai retrimite.', 1;

    DECLARE @Attempt smallint = ISNULL((SELECT MAX(Attempt) FROM sales.EInvoiceSubmission WHERE InvoiceId = @InvoiceId), 0) + 1;
    INSERT INTO sales.EInvoiceSubmission (CompanyId, InvoiceId, Attempt, [Status], XmlContent, CreatedBy)
    VALUES (@CompanyId, @InvoiceId, @Attempt, 1, @Xml, @UserId);
    UPDATE sales.SalesInvoice SET EInvoiceStatus = 1, ModifiedAt = sysutcdatetime(), ModifiedBy = @UserId WHERE Id = @InvoiceId;
    SELECT @Attempt AS Attempt;
END;
