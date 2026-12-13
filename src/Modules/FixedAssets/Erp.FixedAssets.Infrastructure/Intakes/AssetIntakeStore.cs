using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application;
using Erp.FixedAssets.Application.Intakes;
using Erp.FixedAssets.Contracts;

namespace Erp.FixedAssets.Infrastructure.Intakes;

/// <summary>Intrarile de mijloace fixe (fa.usp_AssetIntake_*), in tranzactia sesiunii.</summary>
public sealed class AssetIntakeStore(IDbSession session) : IAssetIntakeStore, IAssetIntakeDetailsStore
{
    public async Task<IReadOnlyList<AssetIntakeListItemDto>> ListAsync(int companyId, byte? status, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_AssetIntake_List",
            new { CompanyId = companyId, Status = status, DateFrom = Date(from), DateTo = Date(to) }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new AssetIntakeListItemDto(r.Id, r.Number, DateOnly.FromDateTime(r.DocumentDate), r.TransactionCode, r.AcquisitionModeCode,
            r.PartnerId, r.PartnerName, r.Status, r.LineCount, FaAmounts.Money(r.TotalValue)))];
    }

    public async Task<AssetIntakeData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetIntake_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        if (h is null)
        {
            return null;
        }

        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var books = (await grid.ReadAsync<BookRow>().ConfigureAwait(false)).ToLookup(b => b.LineNumber);
        return new AssetIntakeData(h.Id, h.TransactionTypeId, h.TransactionCode, h.Behavior, h.Number, DateOnly.FromDateTime(h.DocumentDate),
            DateOnly.FromDateTime(h.AccountingDate), h.AcquisitionModeId, h.AcquisitionModeCode, h.PartnerId, h.PartnerName, h.SourceDocumentRef, h.CurrencyCode,
            h.ExchangeRate, h.CommissionImmediately, h.Status, h.Notes, h.ValidatedAt, Date(h.ReversalDate), h.ReversalReason, h.CreatedAt, h.CreatedBy,
            [.. lines.Select(l => new AssetIntakeLineData(l.Id, l.LineNumber, l.AssetId, l.InventoryNumber, l.Name, l.ItemId, l.ItemVariantId, l.AssetGroupId,
                l.AssetGroupCode, l.ClassificationId, l.ClassificationCode, l.IntakeValue, l.NonDeductibleVat, l.AdditionalCost, l.LocationId,
                l.ResponsibleEmployeeId, l.CostCenterId, l.DepartmentId, l.SerialNumber, l.ManufactureYear, Date(l.WarrantyUntil), l.ParentLineNumber,
                l.SupplierPartnerId, l.SourceDocumentType, l.SourceDocumentId, l.SourceLineId, l.Notes, l.AssetStatus,
                [.. books[l.LineNumber].Select(b => new AssetIntakeBookData(b.BookCode, b.DepreciationProfileId, b.UsefulLifeMonths, b.LifeReasonId,
                    b.PriorDepreciationMonths, b.PriorAccumulatedDepreciation, b.SalvageValue, b.UnitsTotal, Date(b.DepreciationStart), b.OpeningGrossValue,
                    b.OpeningImpairment, b.OpeningRevaluationReserve))], Date(l.OpeningIntakeDate), Date(l.OpeningCommissioningDate), l.CustodyId))],
            h.RowVersion);
    }

    public async Task<SavedIntake> SaveAsync(AssetIntakeRecord intake, int userId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(intake);
        var (lines, books) = Tables(intake.Lines);
        return await session.Connection.QuerySingleAsync<SavedIntake>(Command("fa.usp_AssetIntake_Save", new
        {
            intake.Id, intake.CompanyId, UserId = userId, intake.TransactionTypeId, DocumentDate = Date(intake.DocumentDate),
            AccountingDate = Date(intake.AccountingDate), intake.AcquisitionModeId, intake.PartnerId, intake.SourceDocumentRef, intake.CurrencyCode,
            intake.ExchangeRate, intake.CommissionImmediately, intake.IsLeased, intake.Notes, intake.RowVersion,
            Lines = lines.AsTableValuedParameter("fa.AssetIntakeLineList"), Books = books.AsTableValuedParameter("fa.AssetIntakeBookList"),
        }, ct)).ConfigureAwait(false);
    }

    public async Task<SavedIntake> SaveDetailsAsync(int companyId, int userId, long id, DateOnly accountingDate, bool commissionImmediately, string? notes,
        IReadOnlyList<AssetIntakeLineRecord> lines, byte[] rowVersion, CancellationToken ct)
    {
        var (lineTable, bookTable) = Tables(lines);
        return await session.Connection.QuerySingleAsync<SavedIntake>(Command("fa.usp_AssetIntake_SaveDetails", new
        {
            Id = id, CompanyId = companyId, UserId = userId, AccountingDate = Date(accountingDate), CommissionImmediately = commissionImmediately, Notes = notes,
            RowVersion = rowVersion, Lines = lineTable.AsTableValuedParameter("fa.AssetIntakeLineList"),
            Books = bookTable.AsTableValuedParameter("fa.AssetIntakeBookList"),
        }, ct)).ConfigureAwait(false);
    }

    /// <summary>Liniile si regimurile ca TVP-uri fa.AssetIntakeLineList / fa.AssetIntakeBookList.</summary>
    private static (DataTable Lines, DataTable Books) Tables(IReadOnlyList<AssetIntakeLineRecord> records)
    {
        var lines = new DataTable();
        foreach (var (name, type) in new (string, Type)[]
        {
            ("LineNumber", typeof(short)), ("Name", typeof(string)), ("ItemId", typeof(int)), ("ItemVariantId", typeof(int)), ("AssetGroupId", typeof(int)),
            ("ClassificationId", typeof(int)), ("IntakeValue", typeof(decimal)), ("NonDeductibleVat", typeof(decimal)), ("AdditionalCost", typeof(decimal)),
            ("LocationId", typeof(int)), ("ResponsibleEmployeeId", typeof(int)), ("CostCenterId", typeof(int)), ("DepartmentId", typeof(int)),
            ("SerialNumber", typeof(string)), ("ManufactureYear", typeof(short)), ("WarrantyUntil", typeof(DateTime)), ("ParentLineNumber", typeof(short)),
            ("SupplierPartnerId", typeof(int)), ("SourceDocumentType", typeof(string)), ("SourceDocumentId", typeof(long)), ("SourceLineId", typeof(long)),
            ("Notes", typeof(string)), ("CustodyId", typeof(int)),
        })
        {
            lines.Columns.Add(name, type);
        }

        var books = new DataTable();
        foreach (var (name, type) in new (string, Type)[]
        {
            ("LineNumber", typeof(short)), ("BookCode", typeof(string)), ("DepreciationProfileId", typeof(int)), ("UsefulLifeMonths", typeof(short)),
            ("LifeReasonId", typeof(int)), ("PriorDepreciationMonths", typeof(short)), ("PriorAccumulatedDepreciation", typeof(decimal)),
            ("SalvageValue", typeof(decimal)), ("UnitsTotal", typeof(decimal)),
        })
        {
            books.Columns.Add(name, type);
        }

        foreach (var l in records)
        {
            lines.Rows.Add(l.LineNumber, l.Name, Db(l.ItemId), Db(l.ItemVariantId), l.AssetGroupId, Db(l.ClassificationId), l.IntakeValue, l.NonDeductibleVat,
                l.AdditionalCost, Db(l.LocationId), Db(l.ResponsibleEmployeeId), Db(l.CostCenterId), Db(l.DepartmentId), Db(l.SerialNumber),
                Db(l.ManufactureYear), l.WarrantyUntil is { } w ? w.ToDateTime(TimeOnly.MinValue) : DBNull.Value, Db(l.ParentLineNumber),
                Db(l.SupplierPartnerId), Db(l.SourceDocumentType), Db(l.SourceDocumentId), Db(l.SourceLineId), Db(l.Notes), Db(l.CustodyId));
            foreach (var b in l.Books)
            {
                books.Rows.Add(l.LineNumber, b.BookCode, b.DepreciationProfileId, b.UsefulLifeMonths, Db(b.LifeReasonId), b.PriorDepreciationMonths,
                    b.PriorAccumulatedDepreciation, b.SalvageValue, Db(b.UnitsTotal));
            }
        }

        return (lines, books);
    }

    public Task<PostedIntake> ValidateAsync(int companyId, int userId, long id, byte[] rowVersion, string number, IReadOnlyCollection<long> belowThresholdAssetIds,
        CancellationToken ct)
    {
        var below = new DataTable();
        below.Columns.Add("Id", typeof(long));
        foreach (var assetId in belowThresholdAssetIds.Distinct())
        {
            below.Rows.Add(assetId);
        }

        return PostedAsync("fa.usp_AssetIntake_Validate", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, Number = number,
            BelowThreshold = below.AsTableValuedParameter("core.BigIdList"),
        }, ct);
    }

    public Task<PostedIntake> ReverseAsync(int companyId, int userId, long id, byte[] rowVersion, DateOnly reversalDate, string reason, CancellationToken ct) =>
        PostedAsync("fa.usp_AssetIntake_Reverse", new
        {
            CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion, ReversalDate = Date(reversalDate), Reason = reason,
        }, ct, withCommissionings: true);

    public Task<SavedIntake> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedIntake>(Command("fa.usp_AssetIntake_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<IReadOnlyList<GroupIntakeRef>> ListGroupIntakesAsync(int companyId, int partnerId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<GroupIntakeRef>(Command("fa.usp_AssetIntake_GroupIntakes", new { CompanyId = companyId, PartnerId = partnerId }, ct))
            .ConfigureAwait(false)];

    public async Task<IReadOnlyList<GroupTransferOriginDto>> GroupTransferOriginAsync(int companyId, long intakeId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<GroupTransferOriginDto>(Command("fa.usp_GroupTransfer_Origin",
            new { CompanyId = companyId, AssetIntakeId = intakeId }, ct)).ConfigureAwait(false)];

    private async Task<PostedIntake> PostedAsync(string procedure, object parameters, CancellationToken ct, bool withCommissionings = false)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command(procedure, parameters, ct)).ConfigureAwait(false);
        var assets = (await grid.ReadAsync<PostedRow>().ConfigureAwait(false)).ToList();
        var books = (await grid.ReadAsync<PostedBookRow>().ConfigureAwait(false)).ToLookup(b => b.AssetId);
        var rowVersion = await grid.ReadSingleAsync<byte[]>().ConfigureAwait(false);
        var commissionings = withCommissionings ? (await grid.ReadAsync<long>().ConfigureAwait(false)).ToList() : null;
        return new PostedIntake(
            [.. assets.Select(a => new PostedIntakeAsset(a.AssetId, a.LineNumber, a.InventoryNumber, a.AssetGroupId, a.ClassificationId, a.ParentAssetId,
                a.CostCenterId, [.. books[a.AssetId].Select(b => new AssetBookAmount(b.BookCode, b.GrossValue, b.PriorDepreciation))]))],
            rowVersion, commissionings);
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static object Db<T>(T? value) => value is null ? DBNull.Value : value;

    private static DateTime? Date(DateOnly? date) => date?.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? date) => date is { } d ? DateOnly.FromDateTime(d) : null;

    private sealed record ListRow(long Id, string? Number, DateTime DocumentDate, string TransactionCode, string AcquisitionModeCode, int? PartnerId,
        string? PartnerName, byte Status, int LineCount, decimal TotalValue);

    private sealed record HeaderRow(long Id, int TransactionTypeId, string TransactionCode, string Behavior, string? Number, DateTime DocumentDate,
        DateTime AccountingDate, int AcquisitionModeId, string AcquisitionModeCode, int? PartnerId, string? PartnerName, string? SourceDocumentRef,
        string? CurrencyCode, decimal? ExchangeRate, bool CommissionImmediately, byte Status, string? Notes, DateTime? ValidatedAt, DateTime? ReversalDate,
        string? ReversalReason, DateTime CreatedAt, int CreatedBy, byte[] RowVersion);

    private sealed record LineRow(long Id, short LineNumber, long AssetId, string? InventoryNumber, string Name, int? ItemId, int? ItemVariantId,
        int AssetGroupId, string AssetGroupCode, int? ClassificationId, string? ClassificationCode, decimal IntakeValue, decimal NonDeductibleVat,
        decimal AdditionalCost, int? LocationId, int? ResponsibleEmployeeId, int? CostCenterId, int? DepartmentId, string? SerialNumber, short? ManufactureYear,
        DateTime? WarrantyUntil, short? ParentLineNumber, int? SupplierPartnerId, string? SourceDocumentType, long? SourceDocumentId, long? SourceLineId,
        string? Notes, byte AssetStatus, DateTime? OpeningIntakeDate, DateTime? OpeningCommissioningDate, int? CustodyId);

    private sealed record BookRow(short LineNumber, string BookCode, int DepreciationProfileId, short UsefulLifeMonths, int? LifeReasonId,
        short PriorDepreciationMonths, decimal PriorAccumulatedDepreciation, decimal SalvageValue, decimal? UnitsTotal, DateTime? DepreciationStart,
        decimal? OpeningGrossValue, decimal OpeningImpairment, decimal OpeningRevaluationReserve);

    private sealed record PostedRow(long AssetId, short LineNumber, string InventoryNumber, int AssetGroupId, int? ClassificationId, long? ParentAssetId,
        int? CostCenterId);

    private sealed record PostedBookRow(long AssetId, string BookCode, decimal GrossValue, decimal PriorDepreciation);
}
