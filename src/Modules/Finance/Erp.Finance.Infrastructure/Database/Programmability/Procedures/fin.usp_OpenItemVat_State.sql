CREATE OR ALTER PROCEDURE fin.usp_OpenItemVat_State
    @CompanyId   int,
    @OpenItemIds core.BigIdList READONLY
AS
BEGIN
    -- Starea TVA-ului la incasare pe cote al partidelor date (F3 3.7, R207), pentru CollectionVatLedger, in tranzactia apelantului: fara ea blocarea nu ar tine
    -- pana la scriere, deci apelul e refuzat (51424, SP-03). Partidele se blocheaza in ordinea Id-urilor (SP-16), fiecare cautata dupa cheie (FORCESEEK: un plan
    -- care parcurge tabela ar astepta si dupa partidele altora), ca o alta plata sau nota sa nu socoteasca din aceeasi stare; notele si alocarile se citesc
    -- dupa blocare. Partida fara randuri pe cote (nici ea, nici notele ei) lipseste din rezultat.
    -- Intoarce: 1) documentele: partida (RootId = Id) si notele ei de credit, cu ultima data la care au facut exigibil ceva (fara desfaceri si fara alocarile
    -- desfacute: nu mai sunt plati); 2) randurile lor pe cote, cu ce s-a scris deja exigibil din fiecare; 3) alocarile active ale partidei, cu suma pe partea ei;
    -- IsReversal = alocarea unei note a partidei (oricum ar fi facuta); 4) ce au scris exigibil alocarile desfacute si data la care l-au facut, ca
    -- desfacerea lor sa-l intoarca, nu inaintea ei.
    -- Cand partida data e ea insasi o nota de credit (stornarea unei note), randurile ei lipsesc: nu are ce sa scada nota noua, deci TVA-ul ei e exigibil tot.
    -- Cifre (SP-29): fin.OpenItem.Kind 2 = nota de credit; fin.Allocation.Source 4 = storno; fin.Allocation.Status 1 = activa, 2 = desfacuta.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @@TRANCOUNT = 0
        THROW 51424, N'fin.usp_OpenItemVat_State se apelează doar în tranzacția documentului.', 1;

    DECLARE @Roots TABLE (Id bigint PRIMARY KEY);
    INSERT INTO @Roots (Id)
    SELECT o.Id
    FROM @OpenItemIds AS x
    JOIN fin.OpenItem AS o WITH (UPDLOCK, ROWLOCK, FORCESEEK (PK_OpenItem (Id))) ON o.Id = x.Id
    WHERE o.CompanyId = @CompanyId
    ORDER BY o.Id;

    DECLARE @Items TABLE (RootId bigint, Id bigint, PRIMARY KEY (RootId, Id));
    INSERT INTO @Items (RootId, Id)
    SELECT r.Id, r.Id FROM @Roots AS r
    UNION ALL
    SELECT r.Id, c.Id FROM @Roots AS r JOIN fin.OpenItem AS c ON c.CompanyId = @CompanyId AND c.ReversalOfId = r.Id AND c.Kind = 2;
    DELETE i FROM @Items AS i
    WHERE NOT EXISTS (SELECT 1 FROM @Items AS x JOIN fin.OpenItemVat AS v ON v.OpenItemId = x.Id WHERE x.RootId = i.RootId);

    SELECT i.RootId, o.Id, o.Role, o.PartnerId, o.SourceDocumentType, o.SourceDocumentId, o.Amount, o.AccountingDate, o.CreatedAt,
        (SELECT MAX(e.ExigibilityDate) FROM fin.VatCashEntry AS e
         WHERE e.OpenItemId = o.Id AND e.IsReversal = 0
           AND NOT EXISTS (SELECT 1 FROM fin.Allocation AS a WHERE a.Id = e.AllocationId AND a.Status = 2)) AS LastExigibilityDate
    FROM @Items AS i JOIN fin.OpenItem AS o ON o.Id = i.Id
    ORDER BY i.RootId, o.Id;

    SELECT i.RootId, v.OpenItemId, v.OperationTypeCode, v.VatRateCode, v.VatRatePercent, v.BaseRon, v.VatRon, v.VatOnCollectionRon,
        ISNULL(w.BaseRon, 0) AS ExigibleBaseRon, ISNULL(w.VatRon, 0) AS ExigibleVatRon, ISNULL(w.VatOnCollectionRon, 0) AS ExigibleVatOnCollectionRon
    FROM @Items AS i
    JOIN fin.OpenItem AS r ON r.Id = i.RootId
    JOIN fin.OpenItemVat AS v ON v.OpenItemId = i.Id
    OUTER APPLY (SELECT SUM(e.BaseAmountRon) AS BaseRon, SUM(e.InvoiceVatRon) AS VatRon, SUM(e.VatAmountRon) AS VatOnCollectionRon
                 FROM fin.VatCashEntry AS e
                 WHERE e.OpenItemId = v.OpenItemId AND e.OperationTypeCode = v.OperationTypeCode AND e.VatRateCode = v.VatRateCode) AS w
    WHERE i.Id <> i.RootId OR r.Kind <> 2
    ORDER BY i.RootId, v.OpenItemId, v.Id;

    SELECT a.DebitOpenItemId AS RootId, a.Id, a.DebitAmount AS Amount, a.AllocationDate, a.CreatedAt,
        CAST(CASE WHEN a.Source = 4 OR (c.Kind = 2 AND c.ReversalOfId = a.DebitOpenItemId) THEN 1 ELSE 0 END AS bit) AS IsReversal
    FROM fin.Allocation AS a
    JOIN fin.OpenItem AS c ON c.Id = a.CreditOpenItemId
    WHERE a.CompanyId = @CompanyId AND a.Status = 1 AND a.DebitOpenItemId IN (SELECT RootId FROM @Items)
    UNION ALL
    SELECT a.CreditOpenItemId, a.Id, a.CreditAmount, a.AllocationDate, a.CreatedAt,
        CAST(CASE WHEN a.Source = 4 OR (d.Kind = 2 AND d.ReversalOfId = a.CreditOpenItemId) THEN 1 ELSE 0 END AS bit)
    FROM fin.Allocation AS a
    JOIN fin.OpenItem AS d ON d.Id = a.DebitOpenItemId
    WHERE a.CompanyId = @CompanyId AND a.Status = 1 AND a.CreditOpenItemId IN (SELECT RootId FROM @Items)
    ORDER BY RootId, Id;

    SELECT i.RootId, e.OpenItemId, e.AllocationId, MIN(e.ExigibilityDate) AS ExigibilityDate, e.OperationTypeCode, e.VatRateCode, e.VatRatePercent, SUM(e.BaseAmountRon) AS BaseRon, SUM(e.InvoiceVatRon) AS VatRon,
        SUM(e.VatAmountRon) AS VatOnCollectionRon
    FROM @Items AS i
    JOIN fin.OpenItem AS r ON r.Id = i.RootId
    JOIN fin.VatCashEntry AS e ON e.OpenItemId = i.Id
    JOIN fin.Allocation AS a ON a.Id = e.AllocationId AND a.Status = 2
    WHERE e.VatRateCode IS NOT NULL AND (i.Id <> i.RootId OR r.Kind <> 2)
    GROUP BY i.RootId, e.OpenItemId, e.AllocationId, e.OperationTypeCode, e.VatRateCode, e.VatRatePercent;
END;
