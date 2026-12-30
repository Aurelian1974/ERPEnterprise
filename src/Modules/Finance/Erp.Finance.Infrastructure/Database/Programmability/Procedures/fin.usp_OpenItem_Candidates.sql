CREATE OR ALTER PROCEDURE fin.usp_OpenItem_Candidates
    @CompanyId    int,
    @PartnerId    int,
    @Role         tinyint,
    @CurrencyCode char(3),
    @Side         tinyint,
    @Ids          nvarchar(max) = NULL
AS
BEGIN
    -- Partidele deschise ale partenerului pe o parte (1 debit, 2 credit), in moneda data, blocate pentru alocare (02.02, F3 4.1, 4.2; SP-16:
    -- blocarea in ordinea Id-urilor), intoarse in ordinea FIFO: scadenta, data documentului, Id. @Ids (lista JSON) restrange la partidele date
    -- (facturile indicate), oricare ar fi moneda sau partea, ca apelantul sa poata explica refuzul; odata cu partida unei note de credit pe mai multe facturi se
    -- blocheaza si celelalte parti ale ei (fin.fn_OpenItem_Parts, R160), care nu apar in rezultat. SpvExempt: furnizor din afara Romaniei
    -- sau persoana fizica (F3 3.8). Cifrele (SP-29): core.Partner.PartnerType 4 = persoana fizica.
    -- Pe partenerul efectiv (N5.6): partidele partenerului si ale celor unite in el (core.fn_PartnerMembers); scutirea SPV e a celui efectiv.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Requested TABLE (Id bigint PRIMARY KEY);
    DECLARE @Locked TABLE (Id bigint PRIMARY KEY);
    IF @Ids IS NULL
        INSERT INTO @Locked (Id)
        SELECT o.Id
        FROM fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK)
        WHERE o.CompanyId = @CompanyId AND o.PartnerId IN (SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId)) AND o.Role = @Role
          AND o.OpenAmount <> 0 AND o.CurrencyCode = @CurrencyCode AND ((@Side = 1 AND o.Amount > 0) OR (@Side = 2 AND o.Amount < 0))
        ORDER BY o.Id;
    ELSE
    BEGIN
        INSERT INTO @Requested (Id) SELECT DISTINCT CAST(j.value AS bigint) FROM OPENJSON(@Ids) AS j;
        DECLARE @Parts TABLE (Id bigint PRIMARY KEY);
        INSERT INTO @Parts (Id) SELECT DISTINCT p.Id FROM @Requested AS r CROSS APPLY fin.fn_OpenItem_Parts(@CompanyId, r.Id) AS p;
        INSERT INTO @Locked (Id)
        SELECT o.Id
        FROM @Parts AS p
        JOIN fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK, FORCESEEK (PK_OpenItem (Id))) ON o.Id = p.Id
        WHERE o.CompanyId = @CompanyId AND o.PartnerId IN (SELECT PartnerId FROM core.fn_PartnerMembers(@PartnerId)) AND o.Role = @Role
        ORDER BY o.Id;
    END;

    SELECT o.Id, o.Kind, o.DocumentNo, o.DocumentDate, o.DueDate, o.CurrencyCode, o.Amount, o.OpenAmount, o.IsDisputed, o.IsBlockedForPayment,
        o.EInvoiceStatus, CAST(CASE WHEN p.CountryCode <> 'RO' OR p.PartnerType = 4 THEN 1 ELSE 0 END AS bit) AS SpvExempt,
        CAST(CASE WHEN o.IndexCurrencyCode IS NULL THEN 0 ELSE 1 END AS bit) AS IsIndexed
    FROM @Locked AS l
    JOIN fin.OpenItem AS o ON o.Id = l.Id
    LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = o.PartnerId
    JOIN core.Partner AS p ON p.Id = COALESCE(e.EffectivePartnerId, o.PartnerId)
    WHERE @Ids IS NULL OR l.Id IN (SELECT Id FROM @Requested)
    ORDER BY o.DueDate, o.DocumentDate, o.Id;
END;
