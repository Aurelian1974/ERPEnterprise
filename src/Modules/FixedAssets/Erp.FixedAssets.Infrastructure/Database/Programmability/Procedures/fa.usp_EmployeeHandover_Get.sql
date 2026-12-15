CREATE OR ALTER PROCEDURE fa.usp_EmployeeHandover_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Predarea la plecare (02.15 M6 3.5; pasul M6.6; m6-04): antetul cu persoana si succesorul; pozitiile (mijlocul fix sau obiectul de inventar, locul,
    -- cantitatea si valoarea de la deschidere), rezolvarea si documentul legat cu numarul, tranzactia si starea lui. Pasul M7.7b: bunul tertilor (BT),
    -- fara document; starea documentului este 3 cand bunul restituit e restituit, respectiv cand bunul predat sau ramas e inca activ.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT h.Id, h.Number, h.EmployeeId, CONCAT(e.LastName, N' ', e.FirstName) AS EmployeeName, h.OpenedOn, h.LeaveDate, h.SuccessorEmployeeId,
           CASE WHEN s.Id IS NULL THEN NULL ELSE CONCAT(s.LastName, N' ', s.FirstName) END AS SuccessorName, h.Status, h.ChargeTotal, h.Notes,
           h.ClosedAt, h.RowVersion, h.WithholdingBasis, h.WithholdingAmount
    FROM fa.EmployeeHandover AS h
    JOIN core.Employee AS e ON e.Id = h.EmployeeId
    LEFT JOIN core.Employee AS s ON s.Id = h.SuccessorEmployeeId
    WHERE h.Id = @Id AND h.CompanyId = @CompanyId;

    SELECT i.Id, CASE WHEN i.AssetId IS NOT NULL THEN 'MF' WHEN i.ThirdPartyAssetId IS NOT NULL THEN 'BT' ELSE 'OB' END AS Kind, i.AssetId, i.InUseRecordId,
           COALESCE(a.InventoryNumber, r.IndividualNumber, it.Code, b.InventoryNumber) AS Code, COALESCE(a.Name, it.Name, b.Name) AS Name,
           COALESCE(la.Name, lr.Name, lb.Name) AS LocationName, i.Quantity, i.Value, i.Resolution, i.ResolutionDocumentType, i.ResolutionDocumentId,
           COALESCE(t.Number, d.Number, o.Number) AS DocumentNumber, COALESCE(tt.Code, td.Code, tob.Code) AS DocumentTransactionCode,
           COALESCE(t.Status, d.Status, o.Status,
                    CASE WHEN b.Id IS NULL OR i.Resolution IS NULL THEN NULL
                         WHEN (i.Resolution = 2 AND b.Status = 2) OR (i.Resolution IN (1, 3) AND b.Status = 1) THEN 3 ELSE 1 END) AS DocumentStatus,
           i.ThirdPartyAssetId
    FROM fa.EmployeeHandoverItem AS i
    LEFT JOIN fa.ThirdPartyAsset AS b ON b.Id = i.ThirdPartyAssetId
    LEFT JOIN core.Location AS lb ON lb.Id = b.LocationId
    LEFT JOIN fa.Asset AS a ON a.Id = i.AssetId
    LEFT JOIN fa.AssetPlacement AS p ON p.AssetId = a.Id AND p.ValidTo IS NULL
    LEFT JOIN core.Location AS la ON la.Id = p.LocationId
    LEFT JOIN fa.InUseRecord AS r ON r.Id = i.InUseRecordId
    LEFT JOIN core.Item AS it ON it.Id = r.ItemId
    LEFT JOIN core.Location AS lr ON lr.Id = r.LocationId
    LEFT JOIN fa.AssetTransfer AS t ON i.ResolutionDocumentType = 'FixedAssets.AssetTransfer' AND t.Id = i.ResolutionDocumentId
    LEFT JOIN core.TransactionType AS tt ON tt.Id = t.TransactionTypeId
    LEFT JOIN fa.AssetDisposal AS d ON i.ResolutionDocumentType = 'FixedAssets.AssetDisposal' AND d.Id = i.ResolutionDocumentId
    LEFT JOIN core.TransactionType AS td ON td.Id = d.TransactionTypeId
    LEFT JOIN fa.InUseOperation AS o ON i.ResolutionDocumentType IN ('FixedAssets.InUseTransfer', 'FixedAssets.InUseReturn', 'FixedAssets.InUseWriteOff')
                                       AND o.Id = i.ResolutionDocumentId
    LEFT JOIN core.TransactionType AS tob ON tob.Id = o.TransactionTypeId
    WHERE i.EmployeeHandoverId = @Id
    ORDER BY CASE WHEN i.AssetId IS NOT NULL THEN 0 WHEN i.InUseRecordId IS NOT NULL THEN 1 ELSE 2 END, i.Id;
END;
