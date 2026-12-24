CREATE OR ALTER PROCEDURE core.usp_DocumentLink_Consume
    @CompanyId         int,
    @UserId            int,
    @DestModule        varchar(10),
    @DestDocumentType  varchar(40),
    @DestDocumentId    bigint,
    @TransactionTypeId int,
    @State             tinyint,
    @IgnoreTolerance   bit = 0,
    @AllowOver         bit = 0,
    @Lines             core.DocumentLinkLineList READONLY
AS
BEGIN
    -- Scrierea legaturilor unui document destinatie (02.01, 3.6, regulile 3–5), in tranzactia lui (SP-03):
    -- tranzactia e activa, a firmei si a tipului de document (50041) si permisa rolurilor utilizatorului (50042); sursele sunt de tipul
    -- (50043) si in starea (50044) permise; blocheaza sursele, inlocuieste legaturile in ciorna ale destinatiei (@Lines e setul complet
    -- al legaturilor ei) si verifica disponibilul pe grupul de consum, cu toleranta tranzactiei (50045, doar cu LimitsConsumption = 1).
    -- @State: 1 ciorna (rezerva disponibilul), 2 activa (destinatia se valideaza direct). @IgnoreTolerance: comportamentul interzice toleranta.
    -- @AllowOver: apelantul a verificat dreptul de a accepta peste disponibil si toleranta (Purch.Receipt.AcceptOverTolerance, A4 4.5); fara verificarea 50045.
    -- Regula restului (D2, N1.6): pe sursele masurate in cantitate, preluarea care inchide linia ia valoarea ramasa exacta.
    -- Cifrele (SP-29): legatura (State) 1 ciorna, 2 activa; tranzactia (Mode) 1 manuala, fara document sursa; sursa (Level) 1 pe linie, 2 pe antet,
    -- (Measure) 1 cantitate, 2 valoare in moneda documentului, 3 valoare in lei.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 50028, N'core.usp_DocumentLink_Consume se apelează doar în tranzacția documentului (3.6.2).', 1;
    IF @State NOT IN (1, 2)
        THROW 50021, N'Starea legăturilor trebuie să fie ciornă sau activă.', 1;

    DECLARE @Mode tinyint, @Group varchar(20), @TolerancePct decimal(9,4), @Limits bit, @TypeDocument varchar(40), @Code nvarchar(20);
    SELECT @Mode = t.Mode, @Group = t.ConsumptionGroup, @TolerancePct = CASE WHEN @IgnoreTolerance = 1 THEN 0 ELSE t.OverTolerancePct END,
           @Limits = t.LimitsConsumption, @TypeDocument = t.DocumentType, @Code = t.Code
    FROM core.TransactionType AS t
    WHERE t.Id = @TransactionTypeId AND t.IsActive = 1 AND (t.CompanyId IS NULL OR t.CompanyId = @CompanyId);

    IF @Mode IS NULL OR @TypeDocument <> @DestDocumentType
        THROW 50041, N'Tranzacția aleasă e inactivă, nu e a firmei curente sau nu e pentru acest tip de document.', 1;

    -- Drepturile (3.6.1): fara randuri, tranzactia e a tuturor; altfel a rolurilor listate. ADMIN are drepturi depline (02.01, 3.4).
    IF EXISTS (SELECT 1 FROM core.TransactionTypeRole WHERE TransactionTypeId = @TransactionTypeId)
       AND NOT EXISTS (
            SELECT 1
            FROM core.UserRoleAssignment AS a
            JOIN core.Role AS r ON r.Id = a.RoleId
            WHERE a.UserId = @UserId AND (a.CompanyId IS NULL OR a.CompanyId = @CompanyId)
              AND (r.Code = N'ADMIN' OR EXISTS (SELECT 1 FROM core.TransactionTypeRole AS tr
                                               WHERE tr.TransactionTypeId = @TransactionTypeId AND tr.RoleId = a.RoleId)))
    BEGIN
        DECLARE @Forbidden nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Niciun rol al dumneavoastră nu are voie să folosească tranzacția ', @Code, N'.'));
        THROW 50042, @Forbidden, 1;
    END;

    IF @Mode = 1 AND EXISTS (SELECT 1 FROM @Lines)
        THROW 50043, N'Tranzacția e manuală și nu preia linii din documente sursă.', 1;

    DECLARE @BadType varchar(40) = (
        SELECT TOP (1) l.SourceDocumentType
        FROM @Lines AS l
        WHERE NOT EXISTS (SELECT 1 FROM core.TransactionTypeSource AS s
                          WHERE s.TransactionTypeId = @TransactionTypeId AND s.SourceDocumentType = l.SourceDocumentType));
    IF @BadType IS NOT NULL
    BEGIN
        DECLARE @TypeMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Tranzacția ', @Code, N' nu preia documente de tipul ', @BadType, N'.'));
        THROW 50043, @TypeMessage, 1;
    END;

    -- Nivelul sursei: pe linie cere linia, pe antet nu o are.
    IF EXISTS (SELECT 1 FROM @Lines AS l
               JOIN core.TransactionTypeSource AS s ON s.TransactionTypeId = @TransactionTypeId AND s.SourceDocumentType = l.SourceDocumentType
               WHERE (s.[Level] = 1 AND l.SourceLineId IS NULL) OR (s.[Level] = 2 AND l.SourceLineId IS NOT NULL))
        THROW 50021, N'O legătură nu respectă nivelul sursei (linie sau antet).', 1;

    DECLARE @BadStatus bigint = (
        SELECT TOP (1) l.SourceDocumentId
        FROM @Lines AS l
        JOIN core.TransactionTypeSource AS s ON s.TransactionTypeId = @TransactionTypeId AND s.SourceDocumentType = l.SourceDocumentType
        WHERE s.AllowedStatuses IS NOT NULL
          AND (l.SourceStatus IS NULL
               OR NOT EXISTS (SELECT 1 FROM OPENJSON(s.AllowedStatuses) AS j WHERE TRY_CAST(j.[value] AS tinyint) = l.SourceStatus)));
    IF @BadStatus IS NOT NULL
    BEGIN
        DECLARE @StatusMessage nvarchar(2048) = core.fn_ThrowMessage(CONCAT(N'Documentul sursă ', @BadStatus, N' nu e într-o stare din care tranzacția ', @Code,
            N' poate prelua.'));
        THROW 50044, @StatusMessage, 1;
    END;

    -- Destinatia validata nu-si mai schimba legaturile (regula 5: le activeaza validarea, le dezactiveaza anularea sau stornarea).
    IF EXISTS (SELECT 1 FROM core.DocumentLink
               WHERE DestDocumentType = @DestDocumentType AND DestDocumentId = @DestDocumentId AND State = 2)
        THROW 50046, N'Documentul destinație e validat; legăturile lui nu se mai modifică.', 1;

    DECLARE @Sources core.SourceDocumentList;
    INSERT INTO @Sources (SourceDocumentType, SourceDocumentId)
    SELECT DISTINCT SourceDocumentType, SourceDocumentId FROM @Lines;
    EXEC core.usp_DocumentLink_Lock @Sources = @Sources;

    DELETE FROM core.DocumentLink
    WHERE DestDocumentType = @DestDocumentType AND DestDocumentId = @DestDocumentId AND State = 1;

    -- Cererea pe cheia sursei, in masura ei (1 cantitate, 2 valoare in moneda documentului, 3 valoare in lei).
    DECLARE @Request TABLE (
        SourceDocumentType varchar(40)   NOT NULL,
        SourceDocumentId   bigint        NOT NULL,
        SourceLineId       bigint        NULL,
        Measure            tinyint       NOT NULL,
        Total              decimal(19,6) NULL,
        Requested          decimal(19,6) NULL
    );
    INSERT INTO @Request (SourceDocumentType, SourceDocumentId, SourceLineId, Measure, Total, Requested)
    SELECT l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, s.Measure,
           MAX(CASE s.Measure WHEN 1 THEN l.SourceQty WHEN 2 THEN l.SourceAmount ELSE l.SourceAmountRon END),
           SUM(CASE s.Measure WHEN 1 THEN l.Qty WHEN 2 THEN l.Amount ELSE l.AmountRon END)
    FROM @Lines AS l
    JOIN core.TransactionTypeSource AS s ON s.TransactionTypeId = @TransactionTypeId AND s.SourceDocumentType = l.SourceDocumentType
    GROUP BY l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, s.Measure;

    IF EXISTS (SELECT 1 FROM @Lines AS l
               JOIN core.TransactionTypeSource AS s ON s.TransactionTypeId = @TransactionTypeId AND s.SourceDocumentType = l.SourceDocumentType
               WHERE ISNULL(CASE s.Measure WHEN 1 THEN l.Qty WHEN 2 THEN l.Amount ELSE l.AmountRon END, 0) <= 0)
        THROW 50021, N'Cantitatea sau valoarea preluată trebuie să fie mai mare decât zero.', 1;

    IF @Limits = 1 AND EXISTS (SELECT 1 FROM @Request WHERE Total IS NULL)
        THROW 50021, N'Lipsește cantitatea sau valoarea liniei sursă.', 1;

    IF @Limits = 1 AND @AllowOver = 0
    BEGIN
        DECLARE @Over TABLE (SourceDocumentType varchar(40), SourceDocumentId bigint, SourceLineId bigint NULL, Requested decimal(19,6),
            Available decimal(19,6));
        INSERT INTO @Over
        SELECT r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, r.Requested, r.Total - ISNULL(c.Consumed, 0) - ISNULL(z.ClosedQty, 0)
        FROM @Request AS r
        OUTER APPLY (
            SELECT SUM(x.Measured) AS Consumed
            FROM (
                SELECT CASE r.Measure WHEN 1 THEN d.Qty WHEN 2 THEN d.Amount ELSE d.AmountRon END AS Measured
                FROM core.DocumentLink AS d
                WHERE d.SourceDocumentType = r.SourceDocumentType AND d.SourceDocumentId = r.SourceDocumentId
                  AND d.SourceLineId IS NOT DISTINCT FROM r.SourceLineId AND d.ConsumptionGroup = @Group AND d.State IN (1, 2)) AS x) AS c
        OUTER APPLY (
            SELECT z.ClosedQty
            FROM core.DocumentLineClosure AS z
            WHERE r.Measure = 1 AND z.SourceDocumentType = r.SourceDocumentType AND z.SourceLineId = r.SourceLineId
              AND z.ConsumptionGroup = @Group AND z.ReopenedAt IS NULL) AS z
        WHERE r.Requested > r.Total - ISNULL(c.Consumed, 0) - ISNULL(z.ClosedQty, 0) + r.Total * @TolerancePct / 100;

        IF EXISTS (SELECT 1 FROM @Over)
        BEGIN
            DECLARE @OverMessage nvarchar(2048);
            SELECT TOP (1) @OverMessage = core.fn_ThrowMessage(CONCAT(N'Cantitatea preluată (', FORMAT(o.Requested, 'G29'), N') depășește disponibilul (',
                FORMAT(o.Available, 'G29'), N')', CASE WHEN @TolerancePct > 0 THEN CONCAT(N' plus toleranța de ', FORMAT(@TolerancePct, 'G29'), N' %') END,
                N' pe linia ', ISNULL(CAST(o.SourceLineId AS nvarchar(20)), N'antet'), N' a documentului ', o.SourceDocumentType, N' ',
                o.SourceDocumentId, N'.'))
            FROM @Over AS o
            ORDER BY o.SourceDocumentType, o.SourceDocumentId, o.SourceLineId;
            THROW 50045, @OverMessage, 1;
        END;
    END;

    -- Regula restului (D2, N1.6): pe o sursa masurata in cantitate, legatura unica a destinatiei care ajunge la toata cantitatea liniei ia
    -- valoarea ramasa exacta (valoarea liniei minus valorile preluate deja), ca suma valorilor preluate sa fie valoarea liniei: trei preluari
    -- de cate o treime dintr-o linie de 100,00 dau 33,33 + 33,33 + 33,34. Doar daca toate preluarile anterioare au valoare si restul e pozitiv.
    DECLARE @Rows TABLE (
        RowNo              int IDENTITY(1,1) PRIMARY KEY,
        SourceModule       varchar(10)   NOT NULL,
        SourceDocumentType varchar(40)   NOT NULL,
        SourceDocumentId   bigint        NOT NULL,
        SourceLineId       bigint        NULL,
        DestLineId         bigint        NULL,
        Measure            tinyint       NULL,
        SourceQty          decimal(19,6) NULL,
        SourceAmount       decimal(19,2) NULL,
        SourceAmountRon    decimal(19,2) NULL,
        Qty                decimal(19,6) NULL,
        Amount             decimal(19,2) NULL,
        AmountRon          decimal(19,2) NULL
    );
    INSERT INTO @Rows (SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestLineId, Measure, SourceQty, SourceAmount, SourceAmountRon,
        Qty, Amount, AmountRon)
    SELECT l.SourceModule, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.DestLineId, s.Measure, l.SourceQty, l.SourceAmount,
           l.SourceAmountRon, l.Qty, l.Amount, l.AmountRon
    FROM @Lines AS l
    LEFT JOIN core.TransactionTypeSource AS s ON s.TransactionTypeId = @TransactionTypeId AND s.SourceDocumentType = l.SourceDocumentType;

    UPDATE r
    SET Amount = CASE WHEN r.Amount IS NOT NULL AND r.SourceAmount IS NOT NULL AND o.Links = o.WithAmount AND r.SourceAmount - ISNULL(o.Amount, 0) > 0
                      THEN r.SourceAmount - ISNULL(o.Amount, 0) ELSE r.Amount END,
        AmountRon = CASE WHEN r.AmountRon IS NOT NULL AND r.SourceAmountRon IS NOT NULL AND o.Links = o.WithAmountRon
                              AND r.SourceAmountRon - ISNULL(o.AmountRon, 0) > 0
                         THEN r.SourceAmountRon - ISNULL(o.AmountRon, 0) ELSE r.AmountRon END
    FROM @Rows AS r
    CROSS APPLY (
        SELECT COUNT(*) AS Links, COUNT(d.Amount) AS WithAmount, COUNT(d.AmountRon) AS WithAmountRon, SUM(d.Qty) AS Qty, SUM(d.Amount) AS Amount,
               SUM(d.AmountRon) AS AmountRon
        FROM core.DocumentLink AS d
        WHERE d.SourceDocumentType = r.SourceDocumentType AND d.SourceDocumentId = r.SourceDocumentId
          AND d.SourceLineId IS NOT DISTINCT FROM r.SourceLineId AND d.ConsumptionGroup = @Group AND d.State IN (1, 2)) AS o
    WHERE r.Measure = 1 AND r.SourceQty IS NOT NULL AND r.Qty IS NOT NULL AND ISNULL(o.Qty, 0) + r.Qty >= r.SourceQty
      AND NOT EXISTS (SELECT 1 FROM @Rows AS x
                      WHERE x.RowNo <> r.RowNo AND x.SourceDocumentType = r.SourceDocumentType AND x.SourceDocumentId = r.SourceDocumentId
                        AND x.SourceLineId IS NOT DISTINCT FROM r.SourceLineId);

    INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType,
        DestDocumentId, DestLineId, TransactionTypeId, ConsumptionGroup, Qty, Amount, AmountRon, State, CreatedBy)
    SELECT @CompanyId, r.SourceModule, r.SourceDocumentType, r.SourceDocumentId, r.SourceLineId, @DestModule, @DestDocumentType,
           @DestDocumentId, r.DestLineId, @TransactionTypeId, @Group, r.Qty, r.Amount, r.AmountRon, @State, @UserId
    FROM @Rows AS r
    ORDER BY r.RowNo;
    DECLARE @Count int = @@ROWCOUNT;

    SELECT @Count AS LinkCount;
END;
