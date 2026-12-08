CREATE OR ALTER PROCEDURE intg.usp_AnafCompany_Save
    @CompanyId            int,
    @ConnectionId         int = NULL,
    @EInvoiceSendEnabled  bit,
    @EInvoiceInboxEnabled bit,
    @ETransportEnabled    bit,
    @RowVersion           binary(8) = NULL,
    @UserId               int
AS
BEGIN
    -- Conexiunea si serviciile ANAF ale firmei (02.14, 3.2). CIF-ul se copiaza din firma (cod fiscal numeric, fara RO). @ConnectionId NULL = firma iese din
    -- integrare (randul se sterge; mesajele si cererile raman). 55001 conexiune inexistenta, 55006 versiune diferita, 55007 firma inexistenta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Cif nvarchar(20);
    SELECT @Cif = co.FiscalCode FROM core.Company AS co WHERE co.Id = @CompanyId;
    IF @Cif IS NULL
        THROW 55007, N'Firma nu există.', 1;
    IF @ConnectionId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM intg.AnafConnection AS c WHERE c.Id = @ConnectionId)
        THROW 55001, N'Conexiunea ANAF nu există.', 1;

    DECLARE @Current binary(8);
    SELECT @Current = ac.RowVersion FROM intg.AnafCompany AS ac WITH (UPDLOCK, HOLDLOCK) WHERE ac.CompanyId = @CompanyId;
    IF (@Current IS NULL AND @RowVersion IS NOT NULL) OR (@Current IS NOT NULL AND (@RowVersion IS NULL OR @RowVersion <> @Current))
        THROW 55006, N'Serviciile ANAF ale firmei au fost modificate între timp; reîncărcați pagina.', 1;

    IF @ConnectionId IS NULL
        DELETE FROM intg.AnafCompany WHERE CompanyId = @CompanyId;
    ELSE IF @Current IS NULL
        INSERT INTO intg.AnafCompany (CompanyId, ConnectionId, Cif, EInvoiceSendEnabled, EInvoiceInboxEnabled, ETransportEnabled, CreatedBy)
        VALUES (@CompanyId, @ConnectionId, @Cif, @EInvoiceSendEnabled, @EInvoiceInboxEnabled, @ETransportEnabled, @UserId);
    ELSE
        UPDATE intg.AnafCompany
        SET ConnectionId = @ConnectionId, Cif = @Cif, EInvoiceSendEnabled = @EInvoiceSendEnabled, EInvoiceInboxEnabled = @EInvoiceInboxEnabled,
            ETransportEnabled = @ETransportEnabled, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE CompanyId = @CompanyId;
END;
