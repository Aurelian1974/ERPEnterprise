CREATE OR ALTER FUNCTION sales.fn_QuoteSigns
(
    @CompanyId int,
    @Today     date
)
RETURNS TABLE
AS
RETURN
    -- Termenele ofertelor trimise (V3 11), un rand pe oferta trimisa; lista si contoarele ei le citesc de aici (R258). „Expira curand” = expira in cel mult
    -- QuoteExpiryReminderDays zile; „fara raspuns” = trimisa de cel putin QuoteFollowUpDays zile. Ziua trimiterii e a Romaniei, ca @Today (NET-29).
    -- Starea ofertei (SalesQuote.Status): 6 trimisa.
    SELECT q.Id AS QuoteId, d.DaysToExpiry, d.DaysWithoutAnswer,
           CASE WHEN d.DaysToExpiry BETWEEN 0 AND ISNULL(c.QuoteExpiryReminderDays, 5) THEN 1 ELSE 0 END AS ExpiringSoon,
           CASE WHEN d.DaysWithoutAnswer >= ISNULL(c.QuoteFollowUpDays, 7) THEN 1 ELSE 0 END AS Unanswered
    FROM sales.SalesQuote AS q
    LEFT JOIN sales.SalesSettings AS c ON c.CompanyId = q.CompanyId
    CROSS APPLY (SELECT DATEDIFF(day, @Today, q.ValidUntil) AS DaysToExpiry,
                        DATEDIFF(day, CAST(q.SentAt AT TIME ZONE 'UTC' AT TIME ZONE 'GTB Standard Time' AS date), @Today) AS DaysWithoutAnswer) AS d
    WHERE q.CompanyId = @CompanyId AND q.[Status] = 6;
