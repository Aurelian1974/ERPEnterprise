using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Configuration;

namespace Erp.FixedAssets.Infrastructure.Configuration;

/// <summary>Configurarea Mijloacelor fixe prin procedurile fa (02.15 M1), in tranzactia comuna (IDbSession).</summary>
public sealed class FixedAssetConfigurationStore(IDbSession session) : IFixedAssetConfigurationStore
{
    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Day(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    private CommandDefinition Command(string procedure, object? parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    public async Task<FixedAssetSettingsDto?> GetSettingsAsync(int companyId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<SettingsRow>(Command("fa.usp_FixedAssetSettings_Get", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        return row is null
            ? null
            : new FixedAssetSettingsDto(row.IfrsBookEnabled, row.IntakeFromInvoiceMode, row.AutoCommissionOnIntake, row.DepreciationRunDay,
                row.DepreciationByCostCenter, row.DepreciationPostingDetail, row.ConservationSuspendsBook, row.ConservationSuspendsTax, row.RevaluationMethod,
                row.RevaluationSurplusTransfer, row.BelowThresholdPolicy, row.InUseTracking, row.AutoInUseFromStockIssue, row.InUseIndividualNumbers,
                row.RequireApprovalKinds, row.ComponentDefault, row.CountRequiresScan, Day(row.IfrsEnabledAt), row.RowVersion, row.CapitalizeBorrowingCostsInBook,
                row.PlacementAccountAnalytics, row.CustodyAccountAnalytics, row.InUsePersonAnalytics, row.OpeningRequiresBalance, row.RevaluationPolicyText,
                row.ContributionReserveTaxable, row.LabelLinkBaseUrl);
    }

    public Task<byte[]> SaveSettingsAsync(int companyId, FixedAssetSettingsDto s, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_FixedAssetSettings_Save", new
        {
            CompanyId = companyId, s.IfrsBookEnabled, s.IntakeFromInvoiceMode, s.AutoCommissionOnIntake, s.DepreciationRunDay, s.DepreciationByCostCenter,
            s.DepreciationPostingDetail, s.ConservationSuspendsBook, s.ConservationSuspendsTax, s.RevaluationMethod, s.RevaluationSurplusTransfer,
            s.BelowThresholdPolicy, s.InUseTracking, s.AutoInUseFromStockIssue, s.InUseIndividualNumbers, s.RequireApprovalKinds, s.ComponentDefault,
            s.CountRequiresScan, s.RowVersion, UserId = userId, s.CapitalizeBorrowingCostsInBook, s.PlacementAccountAnalytics, s.CustodyAccountAnalytics,
            s.InUsePersonAnalytics, s.OpeningRequiresBalance, s.RevaluationPolicyText, s.ContributionReserveTaxable, s.LabelLinkBaseUrl,
        }, ct));

    public async Task<IReadOnlyList<AssetThresholdDto>> ListThresholdsAsync(int companyId, CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ThresholdRow>(Command("fa.usp_AssetThreshold_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false))
            .Select(r => new AssetThresholdDto(r.Id, DateOnly.FromDateTime(r.ValidFrom), r.Amount, r.LegalReference))];

    public Task<int> AddThresholdAsync(int companyId, DateOnly validFrom, decimal amount, string legalReference, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<int>(Command("fa.usp_AssetThreshold_Add", new
        {
            CompanyId = companyId, ValidFrom = Day(validFrom), Amount = amount, LegalReference = legalReference, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<DepreciationProfileDto>> ListProfilesAsync(CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<DepreciationProfileDto>(Command("fa.usp_DepreciationProfile_List", null, ct)).ConfigureAwait(false)];

    public Task<SavedItem> SaveProfileAsync(DepreciationProfileDto p, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedItem>(Command("fa.usp_DepreciationProfile_Save", new
        {
            p.Id, p.Code, p.Name, p.Method, p.DegressiveCoefficients, p.AcceleratedFirstYearPct, p.SwitchToLinear, p.StartConvention, p.StopConvention,
            p.RoundingMode, p.UnitsBasis, p.AllowedBooks, p.DefaultLifeMonths, p.IsActive, p.RowVersion, UserId = userId,
        }, ct));

    public async Task<IReadOnlyList<AssetGroupListItemDto>> ListGroupsAsync(int companyId, CancellationToken ct) =>
        [.. await session.Connection.QueryAsync<AssetGroupListItemDto>(Command("fa.usp_AssetGroup_List", new { CompanyId = companyId }, ct)).ConfigureAwait(false)];

    public async Task<AssetGroupEditDto?> GetGroupAsync(int companyId, int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetGroup_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var g = await grid.ReadSingleOrDefaultAsync<GroupRow>().ConfigureAwait(false);
        var books = (await grid.ReadAsync<BookRow>().ConfigureAwait(false)).ToList();
        var allowed = (await grid.ReadAsync<AllowedRow>().ConfigureAwait(false)).ToList();
        if (g is null)
        {
            return null;
        }

        return new AssetGroupEditDto(g.Id, g.Code, g.Name, g.Nature, g.DefaultClassificationId, g.AssetAccountCode, g.DepreciationAccountCode,
            g.DepreciationExpenseAccountCode, g.ImpairmentAccountCode, g.RevaluationReserveAccountCode, g.RevaluationAffectsTax, g.NonDeductibleShare,
            g.FiscalDepreciationCap, g.MinCapitalizationAmount, g.AllowBelowThreshold, g.ComponentPolicy, g.TrackSerialNumber, g.RequireResponsible,
            g.RequireLocation, g.LabelFormatId, g.InventoryNumberSeriesId, g.IsActive,
            [.. books.OrderBy(b => b.BookCode, StringComparer.Ordinal).Select(b => new AssetGroupBookDto(b.BookCode, b.DepreciationProfileId,
                b.DefaultLifeMonths, b.StartConvention,
                [.. allowed.Where(a => a.BookCode == b.BookCode).Select(a => a.DepreciationProfileId).Order()]))],
            g.RowVersion, g.IntangibleKind);
    }

    public Task<SavedItem> SaveGroupAsync(int companyId, AssetGroupEditDto g, int userId, CancellationToken ct)
    {
        var books = new DataTable();
        books.Columns.Add("BookCode", typeof(string));
        books.Columns.Add("DepreciationProfileId", typeof(int));
        books.Columns.Add("DefaultLifeMonths", typeof(short));
        books.Columns.Add("StartConvention", typeof(byte));
        var allowed = new DataTable();
        allowed.Columns.Add("BookCode", typeof(string));
        allowed.Columns.Add("DepreciationProfileId", typeof(int));
        foreach (var b in g.Books)
        {
            books.Rows.Add(b.BookCode, b.DepreciationProfileId, (object?)b.DefaultLifeMonths ?? DBNull.Value, (object?)b.StartConvention ?? DBNull.Value);
            foreach (var profileId in b.AllowedProfileIds.Distinct())
            {
                allowed.Rows.Add(b.BookCode, profileId);
            }
        }

        return session.Connection.QuerySingleAsync<SavedItem>(Command("fa.usp_AssetGroup_Save", new
        {
            CompanyId = companyId, g.Id, g.Code, g.Name, g.Nature, g.DefaultClassificationId, g.AssetAccountCode, g.DepreciationAccountCode,
            g.DepreciationExpenseAccountCode, g.ImpairmentAccountCode, g.RevaluationReserveAccountCode, g.RevaluationAffectsTax, g.NonDeductibleShare,
            g.FiscalDepreciationCap, g.MinCapitalizationAmount, g.AllowBelowThreshold, g.ComponentPolicy, g.TrackSerialNumber, g.RequireResponsible,
            g.RequireLocation, g.LabelFormatId, g.InventoryNumberSeriesId, g.IsActive,
            Books = books.AsTableValuedParameter("fa.AssetGroupBookList"),
            AllowedProfiles = allowed.AsTableValuedParameter("fa.AssetGroupAllowedProfileList"),
            g.RowVersion, UserId = userId, g.IntangibleKind,
        }, ct));
    }

    public async Task<IReadOnlyList<ClassificationNodeDto>> ListClassificationsAsync(CancellationToken ct) =>
        [.. (await session.Connection.QueryAsync<ClassificationRow>(Command("fa.usp_AssetClassification_List", null, ct)).ConfigureAwait(false))
            .Select(r => new ClassificationNodeDto(r.Id, r.Code, r.ParentId, r.Level, r.Name, r.MinLifeYears, r.MaxLifeYears, r.FiscalCategory,
                r.IsSelectable, Day(r.ValidTo)))];

    public async Task<FixedAssetNomenclaturesDto> ListNomenclaturesAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_FixedAssetNomenclature_List", new { CompanyId = companyId }, ct))
            .ConfigureAwait(false);
        var items = (await grid.ReadAsync<NomenclatureItemDto>().ConfigureAwait(false)).ToList();
        var labels = (await grid.ReadAsync<LabelFormatDto>().ConfigureAwait(false)).ToList();
        var series = (await grid.ReadAsync<InventoryNumberSeriesDto>().ConfigureAwait(false)).ToList();
        return new FixedAssetNomenclaturesDto(items, labels, series);
    }

    public Task<SavedItem> SaveNomenclatureAsync(int companyId, NomenclatureItemDto item, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedItem>(Command("fa.usp_FixedAssetNomenclature_Save", new
        {
            CompanyId = companyId, item.Kind, item.Id, item.Code, item.Name, item.ReasonKind, item.IntakeBehavior, item.Flag, item.IsActive, item.RowVersion,
            UserId = userId,
        }, ct));

    public Task<SavedItem> SaveLabelFormatAsync(LabelFormatDto format, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedItem>(Command("fa.usp_LabelFormat_Save", new
        {
            Id = format.Id > 0 ? format.Id : (int?)null, format.Code, format.Name, format.Symbology, format.WidthMm, format.HeightMm, format.Fields,
            format.Material, format.IsActive, format.RowVersion, UserId = userId,
        }, ct));

    public Task<SavedItem> SaveInventoryNumberSeriesAsync(int companyId, InventoryNumberSeriesDto series, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedItem>(Command("fa.usp_InventoryNumberSeries_Save", new
        {
            CompanyId = companyId, Id = series.Id > 0 ? series.Id : (int?)null, series.Kind, series.Prefix, series.NextNumber, series.Padding,
            series.IsDefault, series.IsActive, series.RowVersion, UserId = userId,
        }, ct));

    private sealed record SettingsRow(bool IfrsBookEnabled, byte IntakeFromInvoiceMode, bool AutoCommissionOnIntake, byte DepreciationRunDay,
        bool DepreciationByCostCenter, byte DepreciationPostingDetail, bool ConservationSuspendsBook, bool ConservationSuspendsTax, byte RevaluationMethod,
        byte RevaluationSurplusTransfer, byte BelowThresholdPolicy, byte InUseTracking, bool AutoInUseFromStockIssue, bool InUseIndividualNumbers,
        string RequireApprovalKinds, byte ComponentDefault, bool CountRequiresScan, DateTime? IfrsEnabledAt, byte[] RowVersion, bool CapitalizeBorrowingCostsInBook,
        byte PlacementAccountAnalytics, bool CustodyAccountAnalytics, bool InUsePersonAnalytics, bool OpeningRequiresBalance, string? RevaluationPolicyText,
        bool ContributionReserveTaxable, string? LabelLinkBaseUrl);

    private sealed record ThresholdRow(int Id, DateTime ValidFrom, decimal Amount, string LegalReference);

    private sealed record GroupRow(int Id, string Code, string Name, byte Nature, int? DefaultClassificationId, string AssetAccountCode,
        string? DepreciationAccountCode, string? DepreciationExpenseAccountCode, string? ImpairmentAccountCode, string? RevaluationReserveAccountCode,
        bool RevaluationAffectsTax, decimal? NonDeductibleShare, decimal? FiscalDepreciationCap, decimal? MinCapitalizationAmount, bool AllowBelowThreshold,
        byte ComponentPolicy, bool TrackSerialNumber, bool RequireResponsible, bool RequireLocation, int? LabelFormatId, int? InventoryNumberSeriesId,
        bool IsActive, byte[] RowVersion, byte IntangibleKind = 0);

    private sealed record BookRow(string BookCode, int DepreciationProfileId, short? DefaultLifeMonths, byte? StartConvention);

    private sealed record AllowedRow(string BookCode, int DepreciationProfileId);

    private sealed record ClassificationRow(int Id, string Code, int? ParentId, byte Level, string Name, decimal? MinLifeYears, decimal? MaxLifeYears,
        byte FiscalCategory, bool IsSelectable, DateTime? ValidTo);
}
