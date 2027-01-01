CREATE OR ALTER PROCEDURE purch.usp_SupplierItem_Learn
    @CompanyId     int,
    @PartnerId     int,
    @ItemVariantId int,
    @UomId         int,
    @Lines         purch.SupplierItemLearnList READONLY,
    @ActorId       int
AS
BEGIN
    -- Invatarea din potrivirile confirmate de om (02.04, A1 4.3): liniile date, potrivite toate cu acelasi articol si UM, au de acum randul lor de catalog.
    -- O linie se recunoaste dupa codul furnizorului (fara cod: denumirea) si unitatea furnizorului (goala la linia fara unitate).
    -- Se invata pentru toate firmele (CompanyId NULL). Numai pentru firma curenta, cu randurile generale neatinse: cand randul ales e scris numai pentru ea; cand alta
    -- firma are randuri numai ale ei la furnizorul acesta (ele pot prinde linia si dupa denumire sau cod de bare, deci articolul ales aici i-ar schimba potrivirea);
    -- cand articolul are proprietar (nu e al grupului). Randul invatat al firmei poate sta langa cel general cu acelasi cod si UM (usp_SupplierItem_Save).
    -- SP-25, exceptie: se verifica daca alta firma are randuri proprii la furnizor; ele nu se intorc si nu se schimba.
    -- Randul codului (denumirii) pe articolul si UM-ul alese se completeaza cu unitatile liniilor, denumirea si primul cod de bare; lipsa, se scrie unul invatat (Source = 3).
    -- Unitatile liniilor se iau de pe celelalte randuri ale codului (denumirii). Randul invatat ramas fara nicio unitate se dezactiveaza, cu articolul activ sau nu; cel cu
    -- alte unitati ramane, e al altor linii. Randul scris de om (Source = 1) sau importat (2) nu se dezactiveaza.
    -- Acelasi cod in acelasi UM e un singur articol: randul activ ramas la alt articol, din randurile atinse, opreste invatarea (53001). Linie fara cod si fara denumire: 53016.
    -- Idempotenta. Intoarce randurile dezactivate, pentru evenimentul CatalogFurnizorModificat.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    -- Randul de catalog si evenimentul CatalogFurnizorModificat (scris de ISupplierCatalog in outbox) trebuie sa fie in aceeasi tranzactie (SP-03):
    -- apelantul (comanda din A5) o deschide; fara ea, randul s-ar salva fara eveniment.
    IF @@TRANCOUNT = 0
        THROW 53016, N'purch.usp_SupplierItem_Learn se apelează doar în tranzacție.', 1;

    IF EXISTS (SELECT 1 FROM @Lines WHERE NULLIF(LTRIM(RTRIM(SellerCode)), N'') IS NULL AND SupplierNameSearch IS NULL)
        THROW 53016, N'Linia nu are nici cod, nici denumire de la furnizor; nu se poate învăța.', 1;

    DECLARE @IsSupplier bit = (SELECT IsSupplier FROM core.Partner WHERE Id = @PartnerId AND IsActive = 1);
    IF @IsSupplier IS NULL
        THROW 53015, N'Furnizorul nu există sau este inactiv.', 1;
    IF @IsSupplier = 0
        THROW 53002, N'Partenerul nu are rolul de furnizor.', 1;

    DECLARE @ItemId int, @IsHereOnly bit;
    SELECT @ItemId = i.Id, @IsHereOnly = CASE WHEN i.OwnerCompanyId IS NULL THEN 0 ELSE 1 END
    FROM core.ItemVariant AS v
    JOIN core.Item AS i ON i.Id = v.ItemId AND i.IsActive = 1
    WHERE v.Id = @ItemVariantId AND v.IsActive = 1;
    IF @ItemId IS NULL
        THROW 53015, N'Varianta articolului nu există sau este inactivă.', 1;
    IF NOT EXISTS (SELECT 1 FROM core.v_ItemUom WHERE ItemId = @ItemId AND UomId = @UomId)
        THROW 53005, N'Unitatea de măsură nu face parte din setul articolului.', 1;

    -- Liniile, cu cheia lor: codul sau, fara cod, denumirea. Turn = 1 e linia care da randul cheii; Gtin e primul cod de bare de pe liniile ei; CompanyId e firma pentru
    -- care se invata (NULL = toate).
    CREATE TABLE #Line (
        CodeKey            nvarchar(60)  COLLATE DATABASE_DEFAULT NULL,
        NameKey            nvarchar(300) COLLATE DATABASE_DEFAULT NULL,
        SellerCode         nvarchar(60)  COLLATE DATABASE_DEFAULT NULL,
        SupplierName       nvarchar(300) COLLATE DATABASE_DEFAULT NULL,
        SupplierNameSearch nvarchar(300) COLLATE DATABASE_DEFAULT NULL,
        Gtin               varchar(14)   COLLATE DATABASE_DEFAULT NULL,
        SupplierUomCode    nvarchar(20)  COLLATE DATABASE_DEFAULT NOT NULL,
        Turn               int           NOT NULL,
        CompanyId          int           NULL);

    INSERT INTO #Line (CodeKey, NameKey, SellerCode, SupplierName, SupplierNameSearch, Gtin, SupplierUomCode, Turn)
    SELECT k.CodeKey, k.NameKey, c.SellerCode, NULLIF(LTRIM(RTRIM(l.SupplierName)), N''), l.SupplierNameSearch,
           FIRST_VALUE(g.Gtin) OVER (PARTITION BY k.CodeKey, k.NameKey ORDER BY CASE WHEN g.Gtin IS NULL THEN 1 ELSE 0 END, l.LineNumber),
           LTRIM(RTRIM(l.SupplierUomCode)), ROW_NUMBER() OVER (PARTITION BY k.CodeKey, k.NameKey ORDER BY l.LineNumber)
    FROM @Lines AS l
    CROSS APPLY (VALUES (NULLIF(LTRIM(RTRIM(l.SellerCode)), N''))) AS c (SellerCode)
    CROSS APPLY (VALUES (UPPER(REPLACE(c.SellerCode, N' ', N'')), CASE WHEN c.SellerCode IS NULL THEN l.SupplierNameSearch END)) AS k (CodeKey, NameKey)
    CROSS APPLY (VALUES (NULLIF(LTRIM(RTRIM(l.Gtin)), ''))) AS g (Gtin);

    -- @IsHereOnly = 1: se invata numai pentru firma curenta. READCOMMITTEDLOCK: randul pe care alta firma tocmai il salveaza se asteapta, nu se trece cu vederea; inaintea
    -- blocarilor de mai jos, ca doua firme sa nu se astepte una pe alta. FORCESEEK: se asteapta numai salvarile de la furnizorul acesta.
    IF EXISTS (SELECT 1 FROM purch.SupplierItem WITH (READCOMMITTEDLOCK, FORCESEEK (IX_SupplierItem_Partner (PartnerId)))
               WHERE PartnerId = @PartnerId AND IsActive = 1 AND CompanyId <> @CompanyId)
        SET @IsHereOnly = 1;

    -- Randurile active, generale si ale firmei, cu codul (denumirea) liniilor. IsTarget = 1: pe articolul si UM-ul alese. Blocarea tine pana la commit:
    -- doua invatari ale aceleiasi linii merg pe rand, deci ea nu ajunge pe doua randuri. FORCESEEK: se citesc, deci se blocheaza, numai codurile (denumirile) liniilor;
    -- parcurgerea indexului ar opri si celelalte invatari si salvarile din catalog.
    CREATE TABLE #Row (
        Id        int           NOT NULL PRIMARY KEY,
        CompanyId int           NULL,
        CodeKey   nvarchar(60)  COLLATE DATABASE_DEFAULT NULL,
        NameKey   nvarchar(300) COLLATE DATABASE_DEFAULT NULL,
        IsTarget  bit           NOT NULL);
    INSERT INTO #Row (Id, CompanyId, CodeKey, NameKey, IsTarget)
    SELECT s.Id, s.CompanyId, l.CodeKey, NULL, CASE WHEN s.PurchaseUomId = @UomId AND s.ItemVariantId = @ItemVariantId THEN 1 ELSE 0 END
    FROM #Line AS l
    CROSS JOIN (VALUES (0), (@CompanyId)) AS c (CompanyKey)
    INNER LOOP JOIN purch.SupplierItem AS s WITH (UPDLOCK, HOLDLOCK, FORCESEEK (UX_SupplierItem_Code (PartnerId, CompanyKey, SupplierCodeKey)))
      ON s.PartnerId = @PartnerId AND s.CompanyKey = c.CompanyKey AND s.SupplierCodeKey = l.CodeKey
    WHERE l.Turn = 1 AND s.IsActive = 1 AND s.SupplierCode IS NOT NULL;

    INSERT INTO #Row (Id, CompanyId, CodeKey, NameKey, IsTarget)
    SELECT s.Id, s.CompanyId, NULL, l.NameKey, CASE WHEN s.PurchaseUomId = @UomId AND s.ItemVariantId = @ItemVariantId THEN 1 ELSE 0 END
    FROM #Line AS l
    JOIN purch.SupplierItem AS s WITH (UPDLOCK, HOLDLOCK, FORCESEEK (IX_SupplierItem_NameSearch (SupplierNameSearch))) ON s.SupplierNameSearch = l.NameKey
    WHERE l.Turn = 1 AND s.IsActive = 1 AND s.PartnerId = @PartnerId AND s.SupplierCode IS NULL AND (s.CompanyId IS NULL OR s.CompanyId = @CompanyId);

    UPDATE l
    SET CompanyId = @CompanyId
    FROM #Line AS l
    WHERE @IsHereOnly = 1
       OR EXISTS (SELECT 1 FROM #Row AS r WHERE (r.CodeKey = l.CodeKey OR r.NameKey = l.NameKey) AND r.CompanyId = @CompanyId AND r.IsTarget = 1);

    -- Linia invatata numai pentru firma nu atinge randurile generale.
    DELETE r
    FROM #Row AS r
    WHERE r.CompanyId IS NULL AND EXISTS (SELECT 1 FROM #Line AS l WHERE (l.CodeKey = r.CodeKey OR l.NameKey = r.NameKey) AND l.CompanyId IS NOT NULL);

    -- Si de pe randurile inactive, altfel reactivarea unuia ar aduce linia inapoi pe el. FORCESEEK: se blocheaza numai unitatile liniilor, nu si cele invatate la alti furnizori.
    DELETE u
    FROM (SELECT s.Id, s.CompanyId, l.CompanyId AS LineCompanyId, l.SupplierUomCode
          FROM #Line AS l
          JOIN purch.SupplierItem AS s ON s.PartnerId = @PartnerId AND s.SupplierCodeKey = l.CodeKey
          UNION ALL
          SELECT s.Id, s.CompanyId, l.CompanyId, l.SupplierUomCode
          FROM #Line AS l
          JOIN purch.SupplierItem AS s ON s.PartnerId = @PartnerId AND s.SupplierCode IS NULL AND s.SupplierNameSearch = l.NameKey) AS o
    INNER LOOP JOIN purch.SupplierItemUnit AS u WITH (FORCESEEK (PK_SupplierItemUnit (SupplierItemId, SupplierUomCode)))
      ON u.SupplierItemId = o.Id AND u.SupplierUomCode = o.SupplierUomCode
    WHERE (o.CompanyId = @CompanyId OR (o.CompanyId IS NULL AND o.LineCompanyId IS NULL)) AND NOT EXISTS (SELECT 1 FROM #Row AS r WHERE r.Id = o.Id AND r.IsTarget = 1);

    CREATE TABLE #Released (
        PartnerId     int          NOT NULL,
        ItemVariantId int          NOT NULL,
        SupplierCode  nvarchar(60) COLLATE DATABASE_DEFAULT NULL,
        PurchaseUomId int          NOT NULL,
        IsPreferred   bit          NOT NULL,
        IsActive      bit          NOT NULL);

    -- FORCESEEK pe cheie, la ambele modificari: se blocheaza numai randurile din #Row. Parcurgerea tabelului ar astepta randurile pe care le invata alti furnizori.
    UPDATE s
    SET IsActive = 0, ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    OUTPUT inserted.PartnerId, inserted.ItemVariantId, inserted.SupplierCode, inserted.PurchaseUomId, inserted.IsPreferred, inserted.IsActive INTO #Released
    FROM #Row AS r
    INNER LOOP JOIN purch.SupplierItem AS s WITH (FORCESEEK (PK_SupplierItem (Id))) ON s.Id = r.Id
    WHERE r.IsTarget = 0 AND s.Source = 3 AND NOT EXISTS (SELECT 1 FROM purch.SupplierItemUnit AS u WHERE u.SupplierItemId = s.Id);

    IF EXISTS (SELECT 1 FROM purch.SupplierItem AS s JOIN #Row AS r ON r.Id = s.Id
               WHERE s.IsActive = 1 AND s.SupplierCode IS NOT NULL AND s.PurchaseUomId = @UomId AND s.ItemVariantId <> @ItemVariantId)
        THROW 53001, N'Codul furnizorului este deja legat de altă variantă în acest UM; dezactivați întâi rândul vechi.', 1;

    UPDATE s
    SET SupplierName = COALESCE(s.SupplierName, l.SupplierName), SupplierNameSearch = COALESCE(s.SupplierNameSearch, l.SupplierNameSearch),
        Gtin = COALESCE(s.Gtin, l.Gtin), ModifiedAt = SYSUTCDATETIME(), ModifiedBy = @ActorId
    FROM #Row AS r
    INNER LOOP JOIN purch.SupplierItem AS s WITH (FORCESEEK (PK_SupplierItem (Id))) ON s.Id = r.Id
    JOIN #Line AS l ON l.Turn = 1 AND (l.CodeKey = r.CodeKey OR l.NameKey = r.NameKey)
    WHERE r.IsTarget = 1
      AND ((s.SupplierName IS NULL AND l.SupplierName IS NOT NULL) OR (s.SupplierNameSearch IS NULL AND l.SupplierNameSearch IS NOT NULL)
        OR (s.Gtin IS NULL AND l.Gtin IS NOT NULL));

    -- Randul nou intra si el in #Row, de unde unitatile isi iau randul.
    INSERT INTO purch.SupplierItem (CompanyId, PartnerId, ItemVariantId, SupplierCode, SupplierName, SupplierNameSearch, Gtin, PurchaseUomId, Source, IsActive, CreatedBy)
    OUTPUT inserted.Id, inserted.CompanyId, inserted.SupplierCodeKey, CASE WHEN inserted.SupplierCode IS NULL THEN inserted.SupplierNameSearch END, 1
    INTO #Row (Id, CompanyId, CodeKey, NameKey, IsTarget)
    SELECT l.CompanyId, @PartnerId, @ItemVariantId, l.SellerCode, l.SupplierName, l.SupplierNameSearch, l.Gtin, @UomId, 3, 1, @ActorId
    FROM #Line AS l
    WHERE l.Turn = 1
      AND NOT EXISTS (SELECT 1 FROM #Row AS r WHERE r.IsTarget = 1 AND (r.CodeKey = l.CodeKey OR r.NameKey = l.NameKey));

    INSERT INTO purch.SupplierItemUnit (SupplierItemId, SupplierUomCode, CreatedBy)
    SELECT DISTINCT t.Id, l.SupplierUomCode, @ActorId
    FROM #Line AS l
    CROSS APPLY (SELECT MIN(r.Id) AS Id FROM #Row AS r WHERE r.IsTarget = 1 AND (r.CodeKey = l.CodeKey OR r.NameKey = l.NameKey)) AS t
    WHERE NOT EXISTS (SELECT 1 FROM purch.SupplierItemUnit AS u WHERE u.SupplierItemId = t.Id AND u.SupplierUomCode = l.SupplierUomCode);

    SELECT PartnerId, ItemVariantId, SupplierCode, PurchaseUomId, IsPreferred, IsActive FROM #Released;
END;
