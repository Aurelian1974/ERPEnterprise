CREATE OR ALTER PROCEDURE purch.usp_SupplierPriceList_Activate
    @CompanyId int,
    @Id        int,
    @ActorId   int
AS
BEGIN
    -- Activeaza o ciorna (02.04, A1 3.6). Lista activa a aceluiasi furnizor, in aceeasi firma si moneda, care se suprapune in timp cu aceasta pe
    -- aceeasi varianta, UM si prag, e INLOCUITA daca a inceput inainte si se termina la sau dupa sfarsitul celei noi (cea noua nu are sfarsit sau
    -- il acopera): primeste ValidTo = ziua dinainte si starea 4, in aceeasi tranzactie. Orice alta suprapunere: 53004. Lista lipseste: 53017;
    -- nu e ciorna sau n-are linii: 53016; furnizorul nu mai are rolul: 53002.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @PartnerId int, @Status tinyint, @From date, @To date, @Currency char(3);
    SELECT @PartnerId = PartnerId, @Status = Status, @From = ValidFrom, @To = ValidTo, @Currency = CurrencyCode
    FROM purch.SupplierPriceList WITH (UPDLOCK, HOLDLOCK) WHERE Id = @Id AND CompanyId = @CompanyId;

    IF @Status IS NULL
        THROW 53017, N'Lista de prețuri nu există.', 1;
    IF @Status <> 1
        THROW 53016, N'Doar o listă în stare de ciornă se poate activa.', 1;
    IF NOT EXISTS (SELECT 1 FROM purch.SupplierPriceListLine WHERE PriceListId = @Id)
        THROW 53016, N'Lista trebuie să aibă cel puțin o linie.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1 AND IsSupplier = 1)
        THROW 53002, N'Partenerul nu mai are rolul de furnizor activ.', 1;

    DECLARE @Overlaps TABLE (Id int NOT NULL PRIMARY KEY, ValidFrom date NOT NULL, ValidTo date NULL);
    INSERT INTO @Overlaps (Id, ValidFrom, ValidTo)
    SELECT o.Id, o.ValidFrom, o.ValidTo
    FROM purch.SupplierPriceList AS o WITH (UPDLOCK, HOLDLOCK)
    WHERE o.CompanyId = @CompanyId AND o.PartnerId = @PartnerId AND o.CurrencyCode = @Currency AND o.Status = 2 AND o.Id <> @Id
      AND o.ValidFrom <= ISNULL(@To, '9999-12-31') AND ISNULL(o.ValidTo, '9999-12-31') >= @From
      AND EXISTS (SELECT 1 FROM purch.SupplierPriceListLine AS a
                  JOIN purch.SupplierPriceListLine AS b ON b.ItemVariantId = a.ItemVariantId AND b.UomId = a.UomId AND b.MinQty = a.MinQty
                  WHERE a.PriceListId = o.Id AND b.PriceListId = @Id);

    IF EXISTS (SELECT 1 FROM @Overlaps WHERE NOT (ValidFrom < @From AND (@To IS NULL OR (ValidTo IS NOT NULL AND ValidTo <= @To))))
        THROW 53004, N'Lista se suprapune cu o listă activă a furnizorului pe aceeași variantă și același prag; închideți întâi lista veche.', 1;

    UPDATE o
    SET ValidTo = DATEADD(DAY, -1, @From), Status = 4, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM purch.SupplierPriceList AS o
    JOIN @Overlaps AS x ON x.Id = o.Id;
    DECLARE @Replaced int = @@ROWCOUNT;

    UPDATE purch.SupplierPriceList SET Status = 2, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId WHERE Id = @Id;

    SELECT h.Id AS PriceListId, h.PartnerId, h.CurrencyCode, h.ValidFrom, h.ValidTo, (SELECT COUNT(*) FROM purch.SupplierPriceListLine WHERE PriceListId = h.Id) AS LineCount,
           @Replaced AS ReplacedLists, h.RowVersion
    FROM purch.SupplierPriceList AS h WHERE h.Id = @Id;
END;
