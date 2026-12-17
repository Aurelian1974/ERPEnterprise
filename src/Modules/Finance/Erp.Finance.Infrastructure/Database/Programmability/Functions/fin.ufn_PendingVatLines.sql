CREATE OR ALTER FUNCTION fin.ufn_PendingVatLines (@CompanyId int, @From date, @To date)
RETURNS TABLE
AS
RETURN
    -- Liniile notelor validate pe conturile TVA-ului neexigibil (rolul VatPending la @To, 4428) din perioada, cu partenerul lor (C3 3.4, 3.6; R125).
    -- O linie fara partener il ia pe al partidei documentului numai daca e TVA-ul la incasare al unei facturi (modele mai vechi sau schimbate de
    -- client); TVA-ul avizelor, al receptiilor nefacturate si al marfii cu amanuntul ramane fara partener. IsManual: nota manuala sau stornarea ei.
    -- Folosita de concordanta si de reportarea soldurilor, ca anul urmator sa inceapa cu aceiasi parteneri (SP-12).
    SELECT l.Id AS LineId, l.DebitRon - l.CreditRon AS Amount, COALESCE(l.PartnerId, d.PartnerId) AS PartnerId,
        CAST(CASE WHEN COALESCE(r.SourceKind, e.SourceKind) IN (2, 3) THEN 1 ELSE 0 END AS bit) AS IsManual
    FROM fin.JournalLine AS l
    JOIN fin.JournalEntry AS e ON e.Id = l.EntryId
    JOIN fin.GlAccount AS a ON a.Id = l.AccountId
    JOIN fin.ChartOfAccounts AS h ON h.Id = a.ChartId AND h.Kind = 1
    LEFT JOIN fin.JournalEntry AS r ON r.Id = e.ReversalOfId
    LEFT JOIN fin.PostingModelVariant AS v ON v.Id = COALESCE(r.PostingModelVariantId, e.PostingModelVariantId)
    LEFT JOIN fin.PostingModel AS m ON m.Id = v.ModelId
    -- Stornarea „in negru” are partile inversate, cu totalul de acelasi semn ca nota initiala.
    CROSS APPLY (SELECT CASE WHEN SIGN(r.TotalDebit) = SIGN(e.TotalDebit) THEN 3 - l.Side ELSE l.Side END AS Side) AS s
    -- Pe nota facturii, TVA-ul ei e in creditul 4428 la client si in debit la furnizor; partea cealalta muta TVA-ul avizului sau al receptiei.
    OUTER APPLY (SELECT TOP (1) o.PartnerId FROM fin.OpenItem AS o
                 WHERE l.PartnerId IS NULL AND o.CompanyId = @CompanyId AND o.SourceDocumentType = e.SourceDocumentType AND o.SourceDocumentId = e.SourceDocumentId
                   AND o.IsVatOnCollection = 1
                   AND (m.EventType = 'TvaLaIncasareExigibil' OR (m.EventType IN ('FacturaEmisa', 'FacturaFurnizorValidata') AND s.Side = 3 - o.Role))) AS d
    WHERE e.CompanyId = @CompanyId AND e.Status >= 2 AND e.AccountingDate BETWEEN @From AND @To
      AND EXISTS (SELECT 1 FROM fin.GlAccountRoleAssignment AS q JOIN fin.GlAccount AS c ON c.Id = q.AccountId
                  WHERE q.Role = 'VatPending' AND (q.CompanyId IS NULL OR q.CompanyId = @CompanyId) AND q.ValidFrom <= @To AND (q.ValidTo IS NULL OR q.ValidTo >= @To)
                    AND (a.Code = c.Code OR a.Code LIKE c.Code + N'.%'));
