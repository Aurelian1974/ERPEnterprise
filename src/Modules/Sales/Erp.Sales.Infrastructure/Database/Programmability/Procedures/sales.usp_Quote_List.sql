CREATE OR ALTER PROCEDURE sales.usp_Quote_List
    @CompanyId    int,
    @UserId       int,
    @Today        date,
    @Status       tinyint = NULL,
    @PartnerId    int = NULL,
    @SalesAgentId int = NULL,
    @Search       nvarchar(100) = NULL,
    @ExpiringSoon bit = 0,
    @Unanswered   bit = 0
AS
BEGIN
    -- Lista ofertelor vizibile (V3 11, macheta v3-01): zilele pana la expirare si zilele fara raspuns ale celor trimise; „expira curand” = trimise care
    -- expira in QuoteExpiryReminderDays; „fara raspuns” = trimise de cel putin QuoteFollowUpDays zile.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Scope tinyint = (SELECT Scope FROM sales.fn_UserDataScope(@CompanyId, @UserId));
    DECLARE @Reminder smallint, @FollowUp smallint;
    SELECT @Reminder = QuoteExpiryReminderDays, @FollowUp = QuoteFollowUpDays FROM sales.SalesSettings WHERE CompanyId = @CompanyId;
    DECLARE @Like nvarchar(102) = N'%' + NULLIF(LTRIM(RTRIM(@Search)), N'') + N'%';

    SELECT TOP (1000) q.Id, q.Number, q.DocDate, q.QuoteKind AS Kind, q.PartnerId, p.Name AS PartnerName,
           CAST(CASE WHEN p.IsCustomer = 1 THEN 0 ELSE 1 END AS bit) AS IsProspect, q.SalesAgentId, a.Name AS SalesAgentName, q.CurrencyCode, q.NetAmount,
           q.MaxNetAmount, q.ValidUntil, q.[Status], q.Revision, q.CustomerRfqRef, q.SentAt, q.NextFollowUpDate,
           CASE WHEN q.[Status] = 6 THEN DATEDIFF(day, @Today, q.ValidUntil) END AS DaysToExpiry,
           CASE WHEN q.[Status] = 6 THEN DATEDIFF(day, CAST(q.SentAt AS date), @Today) END AS DaysWithoutAnswer,
           CAST(CASE WHEN q.[Status] = 6 AND DATEDIFF(day, @Today, q.ValidUntil) BETWEEN 0 AND ISNULL(@Reminder, 5) THEN 1 ELSE 0 END AS bit) AS ExpiringSoon
    FROM sales.SalesQuote AS q
    JOIN core.Partner AS p ON p.Id = q.PartnerId
    LEFT JOIN sales.SalesAgent AS a ON a.Id = q.SalesAgentId
    WHERE q.CompanyId = @CompanyId
      AND (@Status IS NULL OR q.[Status] = @Status)
      AND (@PartnerId IS NULL OR q.PartnerId = @PartnerId)
      AND (@SalesAgentId IS NULL OR q.SalesAgentId = @SalesAgentId)
      AND (@Like IS NULL OR q.Number LIKE @Like OR p.Name LIKE @Like OR q.CustomerRfqRef LIKE @Like)
      AND (@ExpiringSoon = 0 OR (q.[Status] = 6 AND DATEDIFF(day, @Today, q.ValidUntil) BETWEEN 0 AND ISNULL(@Reminder, 5)))
      AND (@Unanswered = 0 OR (q.[Status] = 6 AND DATEDIFF(day, CAST(q.SentAt AS date), @Today) >= ISNULL(@FollowUp, 7)))
      AND (@Scope = 1 OR q.PartnerId IN (SELECT PartnerId FROM sales.fn_VisibleCustomers(@CompanyId, @UserId, @Today)))
    ORDER BY q.DocDate DESC, q.Id DESC;
END;
