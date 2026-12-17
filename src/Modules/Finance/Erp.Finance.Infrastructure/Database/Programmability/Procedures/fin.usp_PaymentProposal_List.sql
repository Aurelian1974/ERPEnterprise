CREATE OR ALTER PROCEDURE fin.usp_PaymentProposal_List
    @CompanyId     int,
    @Status        tinyint = NULL,
    @PendingForUser int = NULL
AS
BEGIN
    -- Propunerile firmei, cele mai noi intai (macheta f5-01); cu @PendingForUser, doar cele in aprobare la nivelul pe care il poate aproba
    -- utilizatorul (rolul regulii nivelului urmator), fara cele create sau aprobate deja de el in trimiterea curenta (macheta f5-02).
    -- Furnizorii se numara pe partenerul efectiv, ca in fisa propunerii (N5.6, SP-24).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'GTB Standard Time' AS date);

    SELECT TOP (200) pp.Id, pp.Number, pp.Name, pp.ProposalDate, pp.PlannedPaymentDate, pp.TotalAmountRon, pp.Status, pp.RequiredApprovalLevel,
        pp.CurrentApprovalLevel, uc.DisplayName AS CreatedByName,
        (SELECT COUNT(*) FROM fin.PaymentProposalLine AS l WHERE l.PaymentProposalId = pp.Id AND l.LineStatus IN (1, 3)) AS LineCount,
        (SELECT COUNT(DISTINCT COALESCE(e.EffectivePartnerId, l.PartnerId))
         FROM fin.PaymentProposalLine AS l LEFT JOIN core.v_PartnerEffective AS e ON e.PartnerId = l.PartnerId
         WHERE l.PaymentProposalId = pp.Id AND l.LineStatus IN (1, 3)) AS PartnerCount
    FROM fin.PaymentProposal AS pp
    LEFT JOIN core.[User] AS uc ON uc.Id = pp.CreatedBy
    WHERE pp.CompanyId = @CompanyId AND (@Status IS NULL OR pp.Status = @Status)
      AND (@PendingForUser IS NULL OR (pp.Status = 2 AND pp.CreatedBy <> @PendingForUser
           -- Inclusiv ca inlocuitor pe perioada al unui aprobator (Nucleu 3.4, A2); autorul nu decide nici prin inlocuire.
           AND EXISTS (SELECT 1 FROM core.fn_ActingUsers(@CompanyId, @PendingForUser, @Today) AS x
                       JOIN core.UserRoleAssignment AS ura ON ura.UserId = x.UserId AND (ura.CompanyId = @CompanyId OR ura.CompanyId IS NULL)
                       JOIN fin.PaymentApprovalRule AS r ON r.ApproverRoleId = ura.RoleId
                       WHERE x.UserId <> pp.CreatedBy AND r.CompanyId = @CompanyId AND r.IsActive = 1 AND r.Level = pp.CurrentApprovalLevel + 1
                         AND NOT EXISTS (SELECT 1 FROM fin.PaymentApproval AS a
                                         WHERE a.PaymentProposalId = pp.Id AND a.SubmissionNo = pp.SubmissionNo AND COALESCE(a.OnBehalfOfUserId, a.UserId) = x.UserId))))
    ORDER BY pp.Id DESC;
END;
