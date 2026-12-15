CREATE OR ALTER PROCEDURE fa.usp_AssetConservation_Get
    @CompanyId  int,
    @Id         bigint
AS
BEGIN
    -- Conservarea (ecranul m4-06): antetul cu motivul, documentul sursa al repunerii si repunerea validata a punerii; liniile cu fisa, valoarea BOOK,
    -- regimurile suspendate (la ciorna cele din setari, dupa validare cele fixate pe linie), luna de la care si lunile suspendate (la punerea inca
    -- deschisa, pana in luna curenta a amortizarii).
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @SuspendBook bit, @SuspendTax bit;
    SELECT @SuspendBook = ConservationSuspendsBook, @SuspendTax = ConservationSuspendsTax FROM fa.FixedAssetSettings WHERE CompanyId = @CompanyId;

    SELECT c.Id, c.TransactionTypeId, tt.Code AS TransactionCode, c.ConservationKind, c.Number, c.DocumentDate, c.EffectiveMonth, c.ReasonId,
           r.Name AS ReasonName, c.ExpectedEndDate, c.SourceConservationId, s.Number AS SourceNumber, c.Status, c.Notes, c.ValidatedAt, c.ReversalDate,
           c.ReversalReason, c.CreatedAt, c.CreatedBy, ISNULL(@SuspendBook, 0) AS SettingsSuspendBook, ISNULL(@SuspendTax, 1) AS SettingsSuspendTax,
           c.RowVersion
    FROM fa.AssetConservation AS c
    JOIN core.TransactionType AS tt ON tt.Id = c.TransactionTypeId
    LEFT JOIN fa.AssetReason AS r ON r.Id = c.ReasonId
    LEFT JOIN fa.AssetConservation AS s ON s.Id = c.SourceConservationId
    WHERE c.Id = @Id AND c.CompanyId = @CompanyId;

    SELECT l.Id, l.LineNumber, l.AssetId, a.InventoryNumber, a.Name AS AssetName, a.Status AS AssetStatus, ISNULL(v.GrossValue, 0) AS GrossValue,
           l.SuspendedBooks, l.SuspendedFrom, l.SuspendedMonths, l.IsOpen
    FROM fa.AssetConservationLine AS l
    JOIN fa.AssetConservation AS c ON c.Id = l.AssetConservationId AND c.CompanyId = @CompanyId
    JOIN fa.Asset AS a ON a.Id = l.AssetId
    LEFT JOIN fa.vw_AssetBookBalance AS v WITH (NOEXPAND) ON v.AssetId = l.AssetId AND v.BookCode = 'BOOK'
    WHERE l.AssetConservationId = @Id
    ORDER BY l.LineNumber;
END;
