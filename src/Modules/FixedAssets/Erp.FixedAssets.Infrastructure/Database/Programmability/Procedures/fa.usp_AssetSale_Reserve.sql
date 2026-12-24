CREATE OR ALTER PROCEDURE fa.usp_AssetSale_Reserve
    @CompanyId       int,
    @UserId          int,
    @SalesInvoiceId  bigint,
    @Date            date,
    @Assets          fa.AssetIdList READONLY
AS
BEGIN
    -- Rezervarea fiselor pe factura FV-MF in ciorna (02.15 M5 3.2, 4.5; pasul M5.3), in tranzactia Vanzarilor (SP-03): inlocuieste rezervarile facturii
    -- (lista goala le elibereaza). Fisele firmei (65015), in starile 1-4 (65601), neincluse in alta iesire in ciorna (65604), nerezervate de alta factura
    -- (65603; blocare UPDLOCK pe rezervari, ca doua facturi concurente sa nu ia aceeasi fisa). Intoarce fisele rezervate, cu centrul de cost la @Date.
    -- Cifrele (SP-29): iesirea (AssetDisposal.Status) 1 ciorna; fisa (Asset.Status) 1 asteapta punerea in functiune, 2 in functiune, 3 conservata, 4 amortizata complet.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF EXISTS (SELECT 1 FROM @Assets AS s WHERE NOT EXISTS (SELECT 1 FROM fa.Asset AS a WHERE a.Id = s.Id AND a.CompanyId = @CompanyId))
        THROW 65015, N'O fișă aleasă nu există în firma curentă.', 1;

    DECLARE @Number nvarchar(30), @Message nvarchar(2048);
    SELECT TOP (1) @Number = a.InventoryNumber FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id WHERE a.Status NOT IN (1, 2, 3, 4) ORDER BY a.InventoryNumber;
    IF @Number IS NOT NULL
    BEGIN
        SET @Message = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Number, N' nu mai poate ieși: este deja ieșită, compusă sau anulată.'));
        THROW 65601, @Message, 1;
    END;

    SELECT TOP (1) @Number = a.InventoryNumber
    FROM @Assets AS s JOIN fa.Asset AS a ON a.Id = s.Id
    WHERE EXISTS (SELECT 1 FROM fa.AssetDisposalLine AS l JOIN fa.AssetDisposal AS d ON d.Id = l.AssetDisposalId WHERE l.AssetId = s.Id AND d.Status = 1)
    ORDER BY a.InventoryNumber;
    IF @Number IS NOT NULL
    BEGIN
        SET @Message = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Number, N' este deja pe altă ieșire în ciornă.'));
        THROW 65604, @Message, 1;
    END;

    SELECT TOP (1) @Number = a.InventoryNumber
    FROM @Assets AS s
    JOIN fa.Asset AS a ON a.Id = s.Id
    JOIN fa.AssetSaleReservation AS r WITH (UPDLOCK, HOLDLOCK) ON r.AssetId = s.Id
    WHERE r.SalesInvoiceId <> @SalesInvoiceId
    ORDER BY a.InventoryNumber;
    IF @Number IS NOT NULL
    BEGIN
        SET @Message = core.fn_ThrowMessage(CONCAT(N'Fișa ', @Number, N' este deja pe altă factură de vânzare.'));
        THROW 65603, @Message, 1;
    END;

    DELETE FROM fa.AssetSaleReservation WHERE CompanyId = @CompanyId AND SalesInvoiceId = @SalesInvoiceId AND AssetId NOT IN (SELECT Id FROM @Assets);
    INSERT INTO fa.AssetSaleReservation (CompanyId, AssetId, SalesInvoiceId, CreatedBy)
    SELECT @CompanyId, s.Id, @SalesInvoiceId, @UserId
    FROM @Assets AS s
    WHERE NOT EXISTS (SELECT 1 FROM fa.AssetSaleReservation AS r WHERE r.AssetId = s.Id);

    SELECT a.Id AS AssetId, a.InventoryNumber, a.Name,
           (SELECT TOP (1) p.CostCenterId FROM fa.AssetPlacement AS p
            WHERE p.AssetId = a.Id AND p.ValidFrom <= @Date AND (p.ValidTo IS NULL OR p.ValidTo >= @Date) ORDER BY p.ValidFrom DESC) AS CostCenterId,
           a.Status
    FROM @Assets AS s
    JOIN fa.Asset AS a ON a.Id = s.Id
    ORDER BY a.InventoryNumber;
END;
