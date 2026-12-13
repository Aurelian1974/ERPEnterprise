using System.Data;
using Dapper;
using Erp.Core.Contracts;
using Erp.FixedAssets.Application.Counts;

namespace Erp.FixedAssets.Infrastructure.Counts;

/// <summary>Inventarul (fa.usp_AssetCount_*; pasul M7.1).</summary>
public sealed class AssetCountStore(IDbSession session) : IAssetCountStore
{
    public async Task<IReadOnlyList<AssetCountListItemDto>> ListAsync(int companyId, byte? status, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<ListRow>(Command("fa.usp_AssetCount_List", new { CompanyId = companyId, Status = status }, ct))
            .ConfigureAwait(false);
        return [.. rows.Select(r => new AssetCountListItemDto(r.Id, r.Number, r.TransactionCode, DateOnly.FromDateTime(r.CountDate), Date(r.DueDate),
            r.Status, r.Lines, r.Checked))];
    }

    public async Task<AssetCountData?> GetAsync(int companyId, long id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetCount_Get", new { CompanyId = companyId, Id = id }, ct))
            .ConfigureAwait(false);
        var h = await grid.ReadSingleOrDefaultAsync<HeaderRow>().ConfigureAwait(false);
        var locations = (await grid.ReadAsync<RefRow>().ConfigureAwait(false)).Select(r => new AssetCountRefDto(r.Id, r.Code, r.Name)).ToList();
        var groups = (await grid.ReadAsync<RefRow>().ConfigureAwait(false)).Select(r => new AssetCountRefDto(r.Id, r.Code, r.Name)).ToList();
        var committees = (await grid.ReadAsync<CommitteeRow>().ConfigureAwait(false)).ToList();
        var members = (await grid.ReadAsync<MemberRow>().ConfigureAwait(false)).ToList();
        var committeeLocations = (await grid.ReadAsync<CommitteeLocationRow>().ConfigureAwait(false)).ToList();
        var progress = (await grid.ReadAsync<ProgressRow>().ConfigureAwait(false)).Select(p => new AssetCountProgressData(p.LocationId, p.LocationName,
            p.Lines, p.Checked, p.Assets, p.InUseRecords, p.ThirdParty, p.Documentary, p.BookValue,
            p.FinishedAt is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null)).ToList();
        if (h is null)
        {
            return null;
        }

        return new AssetCountData(h.Id, h.Number, h.TransactionTypeId, h.TransactionCode, DateOnly.FromDateTime(h.CountDate), Date(h.DueDate),
            h.IncludeAssets, h.IncludeInUse, h.IncludeThirdParty, h.DecisionReference, h.Status, h.Notes, h.StartedAt, h.Lines, h.Checked, h.BookValue,
            h.ChangedLines, locations, groups,
            [.. committees.Select(c => new AssetCountCommitteeDto(c.CommitteeNo, c.Name, c.IsCentral,
                [.. members.Where(m => m.CommitteeNo == c.CommitteeNo).Select(m => new AssetCountMemberDto(m.EmployeeId, m.EmployeeName, m.IsChair))],
                [.. committeeLocations.Where(l => l.CommitteeNo == c.CommitteeNo).Select(l => new AssetCountRefDto(l.LocationId, string.Empty, l.LocationName))]))],
            progress, h.RowVersion, h.DecisionAttachmentId, h.DecisionFileName);
    }

    public async Task<IReadOnlyList<AssetCountLineData>> LinesAsync(int companyId, long id, int? locationId, byte? lineKind, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetCount_Lines",
            new { CompanyId = companyId, Id = id, LocationId = locationId, LineKind = lineKind }, ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToList();
        var components = (await grid.ReadAsync<ComponentRow>().ConfigureAwait(false))
            .ToLookup(c => c.LineId, c => new AssetCountComponentData(c.AssetId, c.InventoryNumber, c.Name, c.BookValue));
        return [.. rows.Select(r => new AssetCountLineData(r.Id, r.LineKind, r.AssetId, r.InUseRecordId, r.ThirdPartyAssetId, r.LabelCode, r.Name, r.UomCode,
            r.ExpectedLocationId, r.ExpectedLocationName, r.ExpectedEmployeeId, r.ExpectedEmployeeName, r.ExpectedQuantity, r.BookValue, r.CheckMode,
            r.IsConserved, r.FoundQuantity, r.FoundLocationId, r.FoundLocationName, r.Condition, r.LabelRenewal, r.ScannedAt, r.OwnerName,
            r.ContractNumber, Date(r.ContractStart), r.ImpairedValue, r.ImpairmentReason, components.Contains(r.Id) ? [.. components[r.Id]] : null))];
    }

    public async Task<SavedAssetCount> SaveAsync(int companyId, int userId, AssetCountRecord record, CancellationToken ct)
    {
        var committees = new DataTable();
        committees.Columns.Add("CommitteeNo", typeof(short));
        committees.Columns.Add("Name", typeof(string));
        committees.Columns.Add("IsCentral", typeof(bool));
        var members = new DataTable();
        members.Columns.Add("CommitteeNo", typeof(short));
        members.Columns.Add("EmployeeId", typeof(int));
        members.Columns.Add("IsChair", typeof(bool));
        var committeeLocations = new DataTable();
        committeeLocations.Columns.Add("CommitteeNo", typeof(short));
        committeeLocations.Columns.Add("LocationId", typeof(int));
        foreach (var c in record.Committees)
        {
            committees.Rows.Add(c.CommitteeNo, c.Name, c.IsCentral);
            foreach (var m in c.Members)
            {
                members.Rows.Add(c.CommitteeNo, m.EmployeeId, m.IsChair);
            }

            foreach (var l in c.LocationIds.Distinct())
            {
                committeeLocations.Rows.Add(c.CommitteeNo, l);
            }
        }

        var row = await session.Connection.QuerySingleAsync<SavedRow>(Command("fa.usp_AssetCount_Save", new
        {
            CompanyId = companyId, UserId = userId, record.Id, record.Number, record.TransactionTypeId, CountDate = Day(record.CountDate),
            DueDate = record.DueDate is { } due ? Day(due) : (DateTime?)null, record.IncludeAssets, record.IncludeInUse, record.IncludeThirdParty,
            record.DecisionReference, record.Notes, Locations = Ids(record.LocationIds), Groups = Ids(record.GroupIds),
            Committees = committees.AsTableValuedParameter("fa.AssetCountCommitteeList"), Members = members.AsTableValuedParameter("fa.AssetCountMemberList"),
            CommitteeLocations = committeeLocations.AsTableValuedParameter("fa.AssetCountCommitteeLocationList"), record.RowVersion,
        }, ct)).ConfigureAwait(false);
        return new SavedAssetCount(row.Id, row.RowVersion);
    }

    public async Task<StartedAssetCount> StartAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<StartedRow>(Command("fa.usp_AssetCount_Start",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new StartedAssetCount(id, row.RowVersion, row.Assets, row.InUseRecords, row.ThirdParty);
    }

    public async Task<RefreshedAssetCount> RefreshAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<RefreshedRow>(Command("fa.usp_AssetCount_Refresh",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct)).ConfigureAwait(false);
        return new RefreshedAssetCount(id, row.RowVersion, row.Added, row.Updated, row.Removed);
    }

    public Task<byte[]> CancelAsync(int companyId, int userId, long id, byte[] rowVersion, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_AssetCount_Cancel",
            new { CompanyId = companyId, UserId = userId, Id = id, RowVersion = rowVersion }, ct));

    public async Task<IReadOnlyList<RunningAssetCountDto>> RunningAsync(int companyId, IReadOnlyList<int> locationIds, CancellationToken ct)
    {
        var rows = await session.Connection.QueryAsync<RunningRow>(Command("fa.usp_AssetCount_Running",
            new { CompanyId = companyId, Locations = Ids(locationIds) }, ct)).ConfigureAwait(false);
        return [.. rows.Select(r => new RunningAssetCountDto(r.Id, r.Number, DateOnly.FromDateTime(r.CountDate), r.IncludeAssets, r.IncludeInUse))];
    }

    public async Task<(Application.Register.LabelFormatRow? Format, IReadOnlyList<AssetCountRefDto> Locations)> LocationLabelsAsync(int companyId, long id,
        int? labelFormatId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fa.usp_AssetCount_LocationLabels",
            new { CompanyId = companyId, Id = id, LabelFormatId = labelFormatId }, ct)).ConfigureAwait(false);
        var format = await grid.ReadSingleOrDefaultAsync<Application.Register.LabelFormatRow>().ConfigureAwait(false);
        var locations = (await grid.ReadAsync<RefRow>().ConfigureAwait(false)).Select(r => new AssetCountRefDto(r.Id, r.Code, r.Name)).ToList();
        return (format, locations);
    }

    private static SqlMapper.ICustomQueryParameter Ids(IReadOnlyList<int> ids)
    {
        var table = new DataTable();
        table.Columns.Add("Id", typeof(int));
        foreach (var id in ids.Distinct())
        {
            table.Rows.Add(id);
        }

        return table.AsTableValuedParameter("fa.IntIdList");
    }

    private CommandDefinition Command(string procedure, object parameters, CancellationToken ct) =>
        new(procedure, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private static DateTime Day(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);

    private static DateOnly? Date(DateTime? d) => d is { } v ? DateOnly.FromDateTime(v) : null;

    private sealed record ListRow(long Id, string Number, string TransactionCode, DateTime CountDate, DateTime? DueDate, byte Status, int Lines, int Checked);

    private sealed record HeaderRow(long Id, string Number, int TransactionTypeId, string TransactionCode, DateTime CountDate, DateTime? DueDate,
        bool IncludeAssets, bool IncludeInUse, bool IncludeThirdParty, string? DecisionReference, byte Status, string? Notes, DateTime? StartedAt,
        int Lines, int Checked, decimal BookValue, int ChangedLines, byte[] RowVersion, int? DecisionAttachmentId, string? DecisionFileName);

    public Task<byte[]> SetDecisionAsync(int companyId, int userId, long id, int attachmentId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<byte[]>(Command("fa.usp_AssetCount_SetDecision",
            new { CompanyId = companyId, UserId = userId, Id = id, AttachmentId = attachmentId }, ct));

    private sealed record RefRow(int Id, string Code, string Name);

    private sealed record CommitteeRow(int CommitteeId, short CommitteeNo, string Name, bool IsCentral);

    private sealed record MemberRow(short CommitteeNo, int EmployeeId, string EmployeeName, bool IsChair);

    private sealed record CommitteeLocationRow(short CommitteeNo, int LocationId, string LocationName);

    private sealed record ProgressRow(int? LocationId, string? LocationName, int Lines, int Checked, int Assets, int InUseRecords, int ThirdParty,
        int Documentary, decimal BookValue, DateTime? FinishedAt);

    private sealed record LineRow(long Id, byte LineKind, long? AssetId, long? InUseRecordId, long? ThirdPartyAssetId, string LabelCode, string Name,
        string UomCode, int? ExpectedLocationId, string? ExpectedLocationName, int? ExpectedEmployeeId, string? ExpectedEmployeeName,
        decimal ExpectedQuantity, decimal BookValue, byte CheckMode, bool IsConserved, decimal? FoundQuantity, int? FoundLocationId,
        string? FoundLocationName, byte? Condition, bool LabelRenewal, DateTime? ScannedAt, string? OwnerName, string? ContractNumber,
        DateTime? ContractStart, decimal? ImpairedValue, string? ImpairmentReason);

    private sealed record ComponentRow(long LineId, long AssetId, string? InventoryNumber, string Name, decimal BookValue);

    private sealed record SavedRow(long Id, byte[] RowVersion);

    private sealed record StartedRow(byte[] RowVersion, int Assets, int InUseRecords, int ThirdParty);

    private sealed record RefreshedRow(byte[] RowVersion, int Added, int Updated, int Removed);

    private sealed record RunningRow(long Id, string Number, DateTime CountDate, bool IncludeAssets, bool IncludeInUse);
}
