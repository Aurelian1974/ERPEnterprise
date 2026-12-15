CREATE OR ALTER PROCEDURE fin.usp_PaymentProposal_Recipients
    @CompanyId int,
    @Id        int
AS
BEGIN
    -- Cine trebuie anuntat ca o propunere de plata asteapta decizia nivelului ei curent (F5 4.2 pasul 1; Nucleu 3.4, A2): titularii rolului regulii nivelului
    -- si inlocuitorii lor de azi (core.ApproverSubstitute), fara autor si fara cei care au decis deja un nivel la aceasta trimitere. IsSubstitute = 1 cand
    -- destinatarul primeste propunerea doar ca inlocuitor. WaitingSince = momentul trimiterii sau al ultimei aprobari (de cand asteapta nivelul curent).
    -- Fara niciun destinatar (rol gol, doar autorul il are, utilizatori dezactivati), intoarce un singur rand cu UserId NULL: apelantul alerteaza
    -- Administratorul (F5, cazuri limita). Fara randuri daca propunerea nu e in aprobare.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Today date = CAST(SYSDATETIMEOFFSET() AT TIME ZONE N'E. Europe Standard Time' AS date);
    DECLARE @Number nvarchar(50), @Level tinyint, @Submission int, @Author int, @Since datetime2(3), @Status tinyint;
    SELECT @Number = p.Number, @Level = p.CurrentApprovalLevel + 1, @Submission = p.SubmissionNo, @Author = p.CreatedBy, @Status = p.Status,
           @Since = ISNULL((SELECT MAX(a.DecidedAt) FROM fin.PaymentApproval AS a WHERE a.PaymentProposalId = p.Id AND a.SubmissionNo = p.SubmissionNo), p.SubmittedAt)
    FROM fin.PaymentProposal AS p WHERE p.Id = @Id AND p.CompanyId = @CompanyId;

    IF @Status IS NULL OR @Status <> 2
        RETURN;

    DECLARE @Principals TABLE (UserId int NOT NULL PRIMARY KEY);
    INSERT INTO @Principals (UserId)
    SELECT DISTINCT ura.UserId
    FROM fin.PaymentApprovalRule AS r
    JOIN core.UserRoleAssignment AS ura ON ura.RoleId = r.ApproverRoleId AND (ura.CompanyId = @CompanyId OR ura.CompanyId IS NULL)
    JOIN core.[User] AS u ON u.Id = ura.UserId AND u.IsActive = 1
    WHERE r.CompanyId = @CompanyId AND r.IsActive = 1 AND r.[Level] = @Level AND ura.UserId <> @Author;

    DECLARE @Recipients TABLE (UserId int NOT NULL PRIMARY KEY, IsSubstitute bit NOT NULL);
    INSERT INTO @Recipients (UserId, IsSubstitute)
    SELECT c.UserId, CAST(MIN(c.IsSub) AS bit)
    FROM (
        SELECT p.UserId, 0 AS IsSub, p.UserId AS Principal FROM @Principals AS p
        UNION ALL
        SELECT s.SubstituteUserId, 1, s.UserId
        FROM core.ApproverSubstitute AS s
        JOIN @Principals AS p ON p.UserId = s.UserId
        JOIN core.[User] AS su ON su.Id = s.SubstituteUserId AND su.IsActive = 1
        WHERE s.CompanyId = @CompanyId AND @Today BETWEEN s.ValidFrom AND s.ValidTo
    ) AS c
    WHERE c.UserId <> @Author
      AND NOT EXISTS (SELECT 1 FROM fin.PaymentApproval AS d
                      WHERE d.PaymentProposalId = @Id AND d.SubmissionNo = @Submission AND COALESCE(d.OnBehalfOfUserId, d.UserId) = c.Principal)
    GROUP BY c.UserId;

    SELECT @Number AS Number, @Level AS [Level], @Submission AS SubmissionNo, @Since AS WaitingSince, CAST(r.UserId AS int) AS UserId, r.IsSubstitute
    FROM @Recipients AS r
    UNION ALL
    SELECT @Number, @Level, @Submission, @Since, NULL, CAST(0 AS bit)
    WHERE NOT EXISTS (SELECT 1 FROM @Recipients);
END;
