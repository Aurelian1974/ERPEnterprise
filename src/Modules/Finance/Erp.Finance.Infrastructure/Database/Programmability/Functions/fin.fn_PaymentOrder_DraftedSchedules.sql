CREATE OR ALTER FUNCTION fin.fn_PaymentOrder_DraftedSchedules (@CompanyId int, @WithProposals bit)
RETURNS TABLE
AS
RETURN
    -- Partile partidelor deschise ale firmei aflate deja pe ordine de plata in ciorna (R245) si, cu @WithProposals = 1, in propuneri de plata in aprobare
    -- sau aprobate (R251): cate un rand pe rata atinsa (ScheduleId) sau unul singur, cu ScheduleId NULL, la partida fara rate. Suma pusa la plata acopera
    -- ratele in ordinea scadentei, ca la stingere (F3 3.1, fin.usp_OpenItemSchedule_Refresh); partile neatinse nu apar.
    -- Cifrele (SP-29): PaymentProposal.Status 2 = in aprobare, 3 = aprobata.
    SELECT x.OpenItemId, x.ScheduleId, CASE WHEN x.Covered > x.Rest THEN x.Rest ELSE x.Covered END AS Amount
    FROM (SELECT c.OpenItemId, s.Id AS ScheduleId, ABS(ISNULL(s.OpenAmount, i.OpenAmount)) AS Rest,
              c.Amount - ISNULL(SUM(ABS(s.OpenAmount)) OVER (PARTITION BY c.OpenItemId ORDER BY s.DueDate, s.Id
                                                             ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS Covered
          FROM (SELECT u.OpenItemId, SUM(u.Amount) AS Amount
                FROM (SELECT d.OpenItemId, d.Amount FROM fin.fn_PaymentOrder_DraftedItems(@CompanyId) AS d
                      UNION ALL
                      SELECT l.OpenItemId, l.ProposedAmount
                      FROM fin.PaymentProposal AS pp
                      JOIN fin.PaymentProposalLine AS l ON l.PaymentProposalId = pp.Id
                      WHERE @WithProposals = 1 AND pp.CompanyId = @CompanyId AND pp.Status IN (2, 3) AND l.IsActive = 1) AS u
                GROUP BY u.OpenItemId) AS c
          JOIN fin.OpenItem AS i ON i.Id = c.OpenItemId AND i.CompanyId = @CompanyId AND i.OpenAmount <> 0
          LEFT JOIN fin.OpenItemSchedule AS s ON s.OpenItemId = i.Id AND s.OpenAmount <> 0) AS x
    WHERE x.Covered > 0;
