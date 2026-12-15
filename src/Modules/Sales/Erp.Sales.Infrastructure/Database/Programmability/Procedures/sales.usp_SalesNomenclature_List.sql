CREATE OR ALTER PROCEDURE sales.usp_SalesNomenclature_List
    @Kind tinyint
AS
BEGIN
    -- SP-25, exceptie: nomenclator al instalarii, comun firmelor; tabelele pe firma sunt citite numai pentru legaturi sau folosire in orice firma.
    -- Nomenclatoarele vanzarilor (02.03, V1 3.8), intr-o forma comuna pentru ecranul v1-08: 1 grupe comerciale · 2 canale · 3 moduri de livrare ·
    -- 4 motive. Coloanele proprii unui nomenclator sunt goale la celelalte. IsUsed spune daca valoarea apare deja pe date (codul nu se mai schimba, 52014).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Kind = 1
        SELECT g.Id, CAST(1 AS tinyint) AS Kind, g.Code, g.Name, g.IsSystem, g.IsActive, CAST(NULL AS tinyint) AS ReasonKind, CAST(NULL AS bit) AS RequiresNote,
               CAST(NULL AS tinyint) AS ShippingKind, CAST(NULL AS bit) AS RequiresVehicle, g.PaymentTermDays, g.CreditCheckMode, g.PaymentMethodId,
               CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE CustomerGroupId = g.Id)
                           OR EXISTS (SELECT 1 FROM sales.AgentPortfolio WHERE CustomerGroupId = g.Id) THEN 1 ELSE 0 END AS bit) AS IsUsed, g.RowVersion
        FROM sales.CustomerGroup AS g
        ORDER BY g.Code;
    ELSE IF @Kind = 2
        SELECT c.Id, CAST(2 AS tinyint) AS Kind, c.Code, c.Name, c.IsSystem, c.IsActive, CAST(NULL AS tinyint) AS ReasonKind, CAST(NULL AS bit) AS RequiresNote,
               CAST(NULL AS tinyint) AS ShippingKind, CAST(NULL AS bit) AS RequiresVehicle, CAST(NULL AS smallint) AS PaymentTermDays,
               CAST(NULL AS tinyint) AS CreditCheckMode, CAST(NULL AS int) AS PaymentMethodId,
               CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE SalesChannelId = c.Id) THEN 1 ELSE 0 END AS bit) AS IsUsed, c.RowVersion
        FROM sales.SalesChannel AS c
        ORDER BY c.Code;
    ELSE IF @Kind = 3
        SELECT s.Id, CAST(3 AS tinyint) AS Kind, s.Code, s.Name, s.IsSystem, s.IsActive, CAST(NULL AS tinyint) AS ReasonKind, CAST(NULL AS bit) AS RequiresNote,
               s.Kind AS ShippingKind, s.RequiresVehicle, CAST(NULL AS smallint) AS PaymentTermDays, CAST(NULL AS tinyint) AS CreditCheckMode,
               CAST(NULL AS int) AS PaymentMethodId,
               CAST(CASE WHEN EXISTS (SELECT 1 FROM sales.CustomerTerms WHERE ShippingMethodId = s.Id)
                           OR EXISTS (SELECT 1 FROM sales.CustomerDeliveryPoint WHERE ShippingMethodId = s.Id) THEN 1 ELSE 0 END AS bit) AS IsUsed, s.RowVersion
        FROM sales.ShippingMethod AS s
        ORDER BY s.Code;
    ELSE IF @Kind = 4
        SELECT r.Id, CAST(4 AS tinyint) AS Kind, r.Code, r.Name, r.IsSystem, r.IsActive, r.Kind AS ReasonKind, r.RequiresNote,
               CAST(NULL AS tinyint) AS ShippingKind, CAST(NULL AS bit) AS RequiresVehicle, CAST(NULL AS smallint) AS PaymentTermDays,
               CAST(NULL AS tinyint) AS CreditCheckMode, CAST(NULL AS int) AS PaymentMethodId, CAST(0 AS bit) AS IsUsed, r.RowVersion
        FROM sales.ReasonCode AS r
        ORDER BY r.Kind, r.Code;
    ELSE
        THROW 52019, N'Nomenclatorul vânzărilor nu există.', 1;
END;
