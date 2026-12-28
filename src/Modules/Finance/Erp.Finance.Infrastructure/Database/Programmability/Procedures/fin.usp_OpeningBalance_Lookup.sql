CREATE OR ALTER PROCEDURE fin.usp_OpeningBalance_Lookup
    @CompanyId int,
    @Keys      nvarchar(max)
AS
BEGIN
    -- Validarea importului de solduri initiale (F3 4.9; 02.01, 4.8 pasul 3): pentru fiecare rand (JSON: row, partner, role, key, date,
    -- currency, amount cu semn) partenerul gasit dupa cod sau CUI (cu sau fara „RO”), cel efectiv al lui si daca partida exista deja (importata inainte);
    -- apoi monedele cunoscute. PartnerId e partenerul din fisier, chiar unit in altul: din el se face cheia sursei, iar partida o trece pe cel efectiv importul.
    -- Aceeasi regula ca in fin.usp_OpeningBalance_Import (R157): pe partenerul din fisier conteaza numai numarul, iar pe ceilalti din grup (N5.6, SP-24)
    -- acelasi document inseamna si aceeasi data, moneda si suma.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @K TABLE (RowNumber int PRIMARY KEY, PartnerKey nvarchar(50), Role tinyint, LineKey nvarchar(50), DocumentDate date, CurrencyCode nvarchar(3),
        Amount decimal(19,2));
    INSERT INTO @K (RowNumber, PartnerKey, Role, LineKey, DocumentDate, CurrencyCode, Amount)
    SELECT RowNumber, PartnerKey, Role, LineKey, DocumentDate, CurrencyCode, TRY_CAST(Amount AS decimal(19,2)) -- o suma prea mare nu e a niciunei partide
    FROM OPENJSON(@Keys) WITH (RowNumber int '$.row', PartnerKey nvarchar(50) '$.partner', Role tinyint '$.role', LineKey nvarchar(50) '$.key', DocumentDate date '$.date',
        CurrencyCode nvarchar(3) '$.currency', Amount nvarchar(40) '$.amount');

    DECLARE @Partners TABLE (PartnerKey nvarchar(50) PRIMARY KEY, PartnerId int, EffectivePartnerId int);
    INSERT INTO @Partners (PartnerKey, PartnerId)
    SELECT d.PartnerKey,
        COALESCE((SELECT TOP (1) p.Id FROM core.Partner AS p WHERE p.Code = d.PartnerKey ORDER BY p.Id),
                 (SELECT TOP (1) p.Id FROM core.Partner AS p
                  WHERE p.FiscalCode IS NOT NULL AND (p.FiscalCode = d.PartnerKey OR p.FiscalCode = d.Stripped OR p.FiscalCode = N'RO' + d.Stripped)
                  ORDER BY p.IsActive DESC, p.Id))
    FROM (SELECT DISTINCT PartnerKey, CASE WHEN UPPER(LEFT(PartnerKey, 2)) = N'RO' THEN SUBSTRING(PartnerKey, 3, 50) ELSE PartnerKey END AS Stripped
          FROM @K WHERE PartnerKey IS NOT NULL) AS d;

    UPDATE x SET EffectivePartnerId = COALESCE(e.EffectivePartnerId, x.PartnerId)
    FROM @Partners AS x LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = x.PartnerId;

    DECLARE @Members TABLE (PartnerId int, MemberId int, PRIMARY KEY (PartnerId, MemberId));
    INSERT INTO @Members (PartnerId, MemberId)
    SELECT EffectivePartnerId, EffectivePartnerId FROM @Partners WHERE EffectivePartnerId IS NOT NULL
    UNION
    SELECT e.EffectivePartnerId, e.PartnerId FROM core.v_PartnerEffective AS e WHERE e.EffectivePartnerId IN (SELECT EffectivePartnerId FROM @Partners);

    SELECT k.RowNumber, p.PartnerId, p.EffectivePartnerId,
        CAST(CASE WHEN EXISTS (SELECT 1 FROM @Members AS m JOIN fin.OpenItem AS o ON o.SourceDocumentId = m.MemberId
                               WHERE m.PartnerId = p.EffectivePartnerId AND o.SourceDocumentType = 'Finance.OpeningBalance' AND o.SourceLineKey = k.LineKey
                                 AND o.Role = k.Role AND o.CompanyId = @CompanyId
                                 AND (m.MemberId = p.PartnerId OR (o.DocumentDate = k.DocumentDate AND o.CurrencyCode = k.CurrencyCode AND o.Amount = k.Amount))) THEN 1 ELSE 0 END AS bit) AS AlreadyImported
    FROM @K AS k
    LEFT JOIN @Partners AS p ON p.PartnerKey = k.PartnerKey
    ORDER BY k.RowNumber;

    SELECT Code FROM core.Currency;
END;
