CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_SetInUseIssue
    @CompanyId     int,
    @Id            bigint,
    @InUseIssueId  bigint
AS
BEGIN
    -- Darea OBF-MF creata la validarea trecerii in OB (02.15 M5 3.7; pasul M6.4), in aceeasi tranzactie; numai pe o iesire validata (65405).
    -- Intoarce RowVersion.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE fa.AssetDisposal SET InUseIssueId = @InUseIssueId
    WHERE Id = @Id AND CompanyId = @CompanyId AND Status = 3 AND DisposalKind = 'TO_OB';
    IF @@ROWCOUNT = 0
        THROW 65405, N'Darea în folosință se leagă numai de o trecere în obiecte de inventar validată.', 1;

    SELECT RowVersion FROM fa.AssetDisposal WHERE Id = @Id;
END;
