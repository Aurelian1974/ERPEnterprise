CREATE OR ALTER PROCEDURE fa.usp_AssetDisposal_List
    @CompanyId  int,
    @Status     tinyint = NULL,
    @Kind       varchar(12) = NULL
AS
BEGIN
    -- Iesirile firmei (02.15 M5 3.1), cele mai noi intai: tranzactia, felul, partenerul, fisele si, dupa validare, valoarea bruta si cea neta pe BOOK.
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.Id, d.Number, d.DocumentDate, tt.Code AS TransactionCode, d.DisposalKind, d.Status, r.Name AS ReasonName, p.Name AS PartnerName,
           d.ApprovedAt, x.AssetCount, x.GrossValue, x.NetValue
    FROM fa.AssetDisposal AS d
    JOIN core.TransactionType AS tt ON tt.Id = d.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = d.ReasonId
    LEFT JOIN core.Partner AS p ON p.Id = d.PartnerId
    CROSS APPLY (SELECT COUNT(*) AS AssetCount,
                        (SELECT SUM(k.GrossValue) FROM fa.AssetDisposalLineBook AS k JOIN fa.AssetDisposalLine AS kl ON kl.Id = k.AssetDisposalLineId
                         WHERE kl.AssetDisposalId = d.Id AND k.BookCode = 'BOOK') AS GrossValue,
                        (SELECT SUM(k.NetValue) FROM fa.AssetDisposalLineBook AS k JOIN fa.AssetDisposalLine AS kl ON kl.Id = k.AssetDisposalLineId
                         WHERE kl.AssetDisposalId = d.Id AND k.BookCode = 'BOOK') AS NetValue
                 FROM fa.AssetDisposalLine AS l WHERE l.AssetDisposalId = d.Id) AS x
    WHERE d.CompanyId = @CompanyId
      AND (@Status IS NULL OR d.Status = @Status)
      AND (@Kind IS NULL OR d.DisposalKind = @Kind)
    ORDER BY d.DocumentDate DESC, d.Id DESC;
END;
