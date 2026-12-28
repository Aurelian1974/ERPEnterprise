CREATE OR ALTER PROCEDURE fin.usp_OpeningBalance_Import
    @CompanyId int,
    @Rows      fin.OpeningItemList READONLY,
    @UserId    int
AS
BEGIN
    -- Un lot din importul soldurilor initiale (F3 4.9; 02.01, 4.8 pasul 4), in tranzactia apelantului, pe seturi: partidele noi (cele deja
    -- importate in aceeasi firma se sar, deci reluarea nu dubleaza nimic, F3-A13; alta firma are partidele ei, R127) si profilul financiar al partenerilor fara profil. Restul de plata e valoarea
    -- importata (restul de la data pornirii). Intoarce cate partide s-au creat.
    -- Un partener unit intre validarea fisierului si confirmare: partida si profilul sunt ale celui efectiv (N5.6, SP-24); cheia sursei ramane cu
    -- partenerul din fisier, ca reluarea sa o recunoasca. Acelasi document (numar, data, moneda, suma) importat inainte pe alt partener din
    -- grup conteaza ca importat, iar scris de doua ori in lot intra o data (R157); acelasi numar cu alte valori e alt document, al celuilalt partener.
    -- Aceeasi regula ca la verificarea fisierului (fin.usp_OpeningBalance_Lookup). Dublura din lot se socoteste numai fata de un rand care intra.
    -- Partidele importate se cauta dupa cheia sursei (FORCESEEK): pe tabela goala sau mica, adica la pornire, planul ar putea parcurge toata tabela, iar
    -- blocarea ar tine pe loc si partidele celorlalti.
    -- Profilul nu se creeaza daca unul dintre cei uniti in el il are inca: consumatorul unirii (fin.usp_Partner_Merge) il muta pe cel pastrat, iar un
    -- profil nou, cu valorile implicite, l-ar opri.
    -- Cifrele (SP-29): EInvoiceStatus 0 = nu se aplica (partida preluata nu trece prin SPV).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Members TABLE (PartnerId int, MemberId int, PRIMARY KEY (PartnerId, MemberId));
    INSERT INTO @Members (PartnerId, MemberId)
    SELECT r.PartnerId, m.PartnerId FROM (SELECT DISTINCT PartnerId FROM @Rows) AS r CROSS APPLY core.fn_PartnerMembers(r.PartnerId) AS m;

    DECLARE @New TABLE (RowNumber int PRIMARY KEY);
    INSERT INTO @New (RowNumber)
    SELECT x.RowNumber
    FROM (SELECT r.RowNumber, ROW_NUMBER() OVER (PARTITION BY COALESCE(pe.EffectivePartnerId, r.PartnerId), r.Role, r.LineKey, r.DocumentDate, r.CurrencyCode, r.Amount
                                                 ORDER BY r.RowNumber) AS Place
          FROM @Rows AS r
          LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = r.PartnerId
          WHERE NOT EXISTS (SELECT 1 FROM @Members AS m JOIN fin.OpenItem AS o
                                WITH (UPDLOCK, HOLDLOCK, FORCESEEK (UX_OpenItem_Source (SourceDocumentType, SourceDocumentId, SourceLineKey, Role, CompanyId)))
                                ON o.SourceDocumentId = m.MemberId
                            WHERE m.PartnerId = r.PartnerId AND o.SourceDocumentType = 'Finance.OpeningBalance' AND o.SourceLineKey = r.LineKey
                              AND o.Role = r.Role AND o.CompanyId = @CompanyId
                              AND (m.MemberId = r.PartnerId OR (o.DocumentDate = r.DocumentDate AND o.CurrencyCode = r.CurrencyCode AND o.Amount = r.Amount)))) AS x
    WHERE x.Place = 1;

    DECLARE @Created TABLE (Id bigint);
    INSERT INTO fin.OpenItem (CompanyId, PartnerId, Role, Kind, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineKey, DocumentNo,
        DocumentDate, AccountingDate, DueDate, CurrencyCode, ExchangeRate, Amount, AmountRon, OpenAmount, OpenAmountRon, CarryingRate, VatAmount, VatAmountRon, IsVatOnCollection,
        GlAccountCode, EInvoiceStatus, CreatedBy)
    OUTPUT inserted.Id INTO @Created (Id)
    SELECT @CompanyId, COALESCE(pe.EffectivePartnerId, r.PartnerId), r.Role, r.Kind, 'Finance', 'Finance.OpeningBalance', r.PartnerId, r.LineKey, r.DocumentNo,
        r.DocumentDate, r.DocumentDate, r.DueDate, r.CurrencyCode, r.ExchangeRate, r.Amount, r.AmountRon, r.Amount, r.AmountRon, r.ExchangeRate, 0, r.VatAmountRon, r.IsVatOnCollection,
        r.GlAccountCode, 0, @UserId
    FROM @New AS n
    JOIN @Rows AS r ON r.RowNumber = n.RowNumber
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = r.PartnerId;

    INSERT INTO fin.PartnerFinanceProfile (CompanyId, PartnerId, Role, CreatedBy)
    SELECT DISTINCT @CompanyId, x.PartnerId, r.Role, @UserId
    FROM @Rows AS r
    LEFT JOIN core.v_PartnerEffective AS pe ON pe.PartnerId = r.PartnerId
    CROSS APPLY (SELECT COALESCE(pe.EffectivePartnerId, r.PartnerId) AS PartnerId) AS x
    WHERE NOT EXISTS (SELECT 1 FROM fin.PartnerFinanceProfile AS p WITH (UPDLOCK, HOLDLOCK)
                      WHERE p.CompanyId = @CompanyId AND p.Role = r.Role
                        AND p.PartnerId IN (SELECT m.PartnerId FROM core.fn_PartnerMembers(x.PartnerId) AS m));

    SELECT COUNT(*) FROM @Created;
END;
