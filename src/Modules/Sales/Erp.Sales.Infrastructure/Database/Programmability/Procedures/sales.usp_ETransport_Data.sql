CREATE OR ALTER PROCEDURE sales.usp_ETransport_Data
    @CompanyId      int,
    @DeliveryNoteId bigint,
    @LoadingLocationId     int = NULL,
    @ConsignmentLocationId int = NULL
AS
BEGIN
    -- Datele declaratiei e-Transport a avizului (02.03, V4 3.7): partenerul (codul fiscal, tara), locul de incarcare (locatia gestiunii), locul de descarcare
    -- (punctul de livrare, gestiunea de consignatie sau adresa implicita a clientului), transportatorul, daca tara de destinatie e in UE, apoi liniile (codul
    -- NC, denumirea, cantitatea de baza cu UM-ul UN/ECE, masa neta si bruta, valoarea fara TVA in lei sau, la consignatie, costul).
    -- Locatiile gestiunilor (de livrare si de consignatie) vin de la Inventar, prin IWarehouseLookup.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SELECT p.FiscalCode AS PartnerTaxId, p.Name AS PartnerName, p.CountryCode AS PartnerCountryCode,
           wl.CountryCode AS LoadingCountryCode, wl.CountyCode AS LoadingCountyCode, wl.City AS LoadingCity, wl.Address AS LoadingStreet,
           COALESCE(cl.CountryCode, pad.CountryCode, def.CountryCode, p.CountryCode) AS UnloadingCountryCode,
           COALESCE(cl.CountyCode, pad.CountyCode, def.CountyCode) AS UnloadingCountyCode,
           COALESCE(cl.City, pad.City, def.City) AS UnloadingCity, COALESCE(cl.Address, pad.Address, def.Address) AS UnloadingStreet,
           cp.FiscalCode AS CarrierTaxId, cp.Name AS CarrierName, cp.CountryCode AS CarrierCountryCode,
           CAST(ISNULL(c.IsEu, 0) AS bit) AS DestinationIsEu
    FROM sales.SalesDeliveryNote AS d
    JOIN core.Partner AS p ON p.Id = d.PartnerId
    LEFT JOIN core.Location AS wl ON wl.Id = @LoadingLocationId AND wl.CompanyId = d.CompanyId
    LEFT JOIN core.Location AS cl ON cl.Id = @ConsignmentLocationId AND cl.CompanyId = d.CompanyId
    LEFT JOIN sales.CustomerDeliveryPoint AS dp ON dp.Id = d.DeliveryPointId
    LEFT JOIN core.PartnerAddress AS pad ON pad.Id = dp.PartnerAddressId
    OUTER APPLY (SELECT TOP (1) a.CountryCode, a.CountyCode, a.City, a.Address FROM core.PartnerAddress AS a
                 WHERE a.PartnerId = d.PartnerId AND a.IsActive = 1 ORDER BY a.IsDefault DESC, a.Id) AS def
    LEFT JOIN core.Country AS c ON c.Code = COALESCE(cl.CountryCode, pad.CountryCode, def.CountryCode, p.CountryCode)
    LEFT JOIN core.Partner AS cp ON cp.Id = d.CarrierPartnerId
    WHERE d.Id = @DeliveryNoteId AND d.CompanyId = @CompanyId;

    SELECT ISNULL(i.CnCode, '') AS CnCode, v.Name, l.QtyBase AS Qty, u.UneceCode, CAST(ISNULL(i.NetWeightKg, 0) * l.QtyBase AS decimal(19,3)) AS NetWeightKg,
           CAST(ISNULL(i.GrossWeightKg, 0) * l.QtyBase AS decimal(19,3)) AS GrossWeightKg,
           CASE WHEN d.ConsignmentWarehouseId IS NOT NULL THEN ISNULL(l.CostAmountRon, 0) ELSE l.NetAmountRon END AS ValueRon
    FROM sales.SalesDeliveryNoteLine AS l
    JOIN sales.SalesDeliveryNote AS d ON d.Id = l.DeliveryNoteId
    JOIN core.ItemVariant AS v ON v.Id = l.ItemVariantId
    JOIN core.Item AS i ON i.Id = v.ItemId
    JOIN core.UnitOfMeasure AS u ON u.Id = i.BaseUomId
    WHERE d.Id = @DeliveryNoteId AND d.CompanyId = @CompanyId
    ORDER BY l.[LineNo];
END;
