CREATE OR ALTER PROCEDURE purch.usp_PurchaseApproval_Waiting
    @CompanyId int
AS
BEGIN
    -- Documentele „De aprobat” (comenzi si referate) ale firmei si momentul de cand asteapta nivelul curent: trimiterea sau ultima decizie de aprobare
    -- a trimiterii curente (02.04, A2 3.2 regula 6: retrimiterea dupa ApprovalReminderHours).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT CAST('PurchaseOrder' AS varchar(40)) AS DocumentType, o.Id AS DocumentId,
           ISNULL((SELECT MAX(a.DecidedAt) FROM purch.PurchaseApproval AS a
                   WHERE a.CompanyId = o.CompanyId AND a.DocumentType = 'PurchaseOrder' AND a.DocumentId = o.Id AND a.DecidedAt >= o.SubmittedAt), o.SubmittedAt) AS WaitingSince
    FROM purch.PurchaseOrder AS o
    WHERE o.CompanyId = @CompanyId AND o.[Status] = 2 AND o.SubmittedAt IS NOT NULL
    UNION ALL
    SELECT CAST('PurchaseRequest' AS varchar(40)), r.Id,
           ISNULL((SELECT MAX(a.DecidedAt) FROM purch.PurchaseApproval AS a
                   WHERE a.CompanyId = r.CompanyId AND a.DocumentType = 'PurchaseRequest' AND a.DocumentId = r.Id AND a.DecidedAt >= r.SubmittedAt), r.SubmittedAt)
    FROM purch.PurchaseRequest AS r
    WHERE r.CompanyId = @CompanyId AND r.[Status] = 2 AND r.SubmittedAt IS NOT NULL;
END;
