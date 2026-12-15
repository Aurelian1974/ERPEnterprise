CREATE OR ALTER PROCEDURE fin.usp_PaymentProposal_AwaitingSince
    @CompanyId int,
    @CutoffUtc datetime2(3)
AS
BEGIN
    -- Propunerile de plata in aprobare al caror nivel curent asteapta de la @CutoffUtc sau mai mult (F5 4.2: reamintirea dupa 24 de ore). Momentul de la care
    -- se asteapta e trimiterea sau ultima aprobare a trimiterii curente.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.Id
    FROM fin.PaymentProposal AS p
    WHERE p.CompanyId = @CompanyId AND p.Status = 2
      AND ISNULL((SELECT MAX(a.DecidedAt) FROM fin.PaymentApproval AS a WHERE a.PaymentProposalId = p.Id AND a.SubmissionNo = p.SubmissionNo), p.SubmittedAt) <= @CutoffUtc
    ORDER BY p.Id;
END;
