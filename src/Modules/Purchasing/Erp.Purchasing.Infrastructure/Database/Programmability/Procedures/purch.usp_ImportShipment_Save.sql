CREATE OR ALTER PROCEDURE purch.usp_ImportShipment_Save
    @Id                   bigint = NULL,
    @CompanyId            int,
    @Number               nvarchar(30) = NULL,
    @PartnerId            int,
    @Incoterm             char(3) = NULL,
    @IncotermPlace        nvarchar(100) = NULL,
    @TransportModeCode    char(1) = NULL,
    @ContainerOrVehicleNo nvarchar(40) = NULL,
    @Uit                  varchar(20) = NULL,
    @Etd                  date = NULL,
    @Eta                  date = NULL,
    @ArrivedAt            date = NULL,
    @Status               tinyint,
    @Notes                nvarchar(500) = NULL,
    @Documents            nvarchar(max),
    @ExpectedCosts        nvarchar(max),
    @RowVersion           binary(8) = NULL,
    @UserId               int
AS
BEGIN
    -- Dosarul de import (02.04 A6 3.3), doar pentru urmarire: numarul dat sau „IMP” + urmatorul numar al firmei, documentele si costurile asteptate rescrise.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF (@Incoterm IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.DeliveryTerm WHERE Code = @Incoterm AND IsActive = 1))
       OR (@TransportModeCode IS NOT NULL AND NOT EXISTS (SELECT 1 FROM core.TransportMode WHERE Code = @TransportModeCode AND IsActive = 1))
        THROW 50021, N'Termenul de livrare sau modul de transport nu există.', 1;

    BEGIN TRANSACTION;
    IF @Id IS NULL
    BEGIN
        IF @Number IS NULL
            SET @Number = CONCAT(N'IMP ', RIGHT(CONCAT(N'0000', (SELECT COUNT(*) + 1 FROM purch.ImportShipment WITH (UPDLOCK, HOLDLOCK) WHERE CompanyId = @CompanyId)), 4));
        INSERT INTO purch.ImportShipment (CompanyId, Number, PartnerId, Incoterm, IncotermPlace, TransportModeCode, ContainerOrVehicleNo, Uit, Etd, Eta, ArrivedAt,
            [Status], Notes, CreatedBy)
        VALUES (@CompanyId, @Number, @PartnerId, @Incoterm, @IncotermPlace, @TransportModeCode, @ContainerOrVehicleNo, @Uit, @Etd, @Eta, @ArrivedAt, @Status, @Notes,
            @UserId);
        SET @Id = SCOPE_IDENTITY();
    END
    ELSE
    BEGIN
        UPDATE purch.ImportShipment
        SET Number = ISNULL(@Number, Number), PartnerId = @PartnerId, Incoterm = @Incoterm, IncotermPlace = @IncotermPlace, TransportModeCode = @TransportModeCode,
            ContainerOrVehicleNo = @ContainerOrVehicleNo, Uit = @Uit, Etd = @Etd, Eta = @Eta, ArrivedAt = @ArrivedAt, [Status] = @Status, Notes = @Notes,
            ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @UserId
        WHERE Id = @Id AND CompanyId = @CompanyId AND RowVersion = @RowVersion;
        IF @@ROWCOUNT = 0
            THROW 53014, N'Dosarul a fost modificat de alt utilizator; reîncărcați datele.', 1;
        DELETE FROM purch.ImportShipmentDocument WHERE ShipmentId = @Id;
        DELETE FROM purch.ImportShipmentExpectedCost WHERE ShipmentId = @Id;
    END;

    INSERT INTO purch.ImportShipmentDocument (ShipmentId, DocumentType, DocumentId)
    SELECT DISTINCT @Id, DocumentType, DocumentId FROM OPENJSON(@Documents) WITH (DocumentType varchar(40), DocumentId bigint);
    INSERT INTO purch.ImportShipmentExpectedCost (ShipmentId, Component, Description, EstimatedRon, InvoiceId)
    SELECT @Id, Component, Description, EstimatedRon, InvoiceId
    FROM OPENJSON(@ExpectedCosts) WITH (Component tinyint, Description nvarchar(200), EstimatedRon decimal(19,4), InvoiceId bigint);
    COMMIT;

    SELECT @Id;
END;
