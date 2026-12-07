using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Finance.Application.Accounting;
using Erp.Finance.Contracts.Accounting;

namespace Erp.Finance.Infrastructure.Accounting;

/// <summary>Modelele prin fin.usp_PostingModel_*, fin.usp_PostingModelVariant_SaveLines, fin.usp_JournalEntrySource_Get (NET-06).</summary>
public sealed class PostingModelStore(IDbSession session) : IPostingModelStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<PostingModelItemDto>> ListAsync(CancellationToken ct) =>
        (await session.Connection.QueryAsync<PostingModelItemDto>(Command("fin.usp_PostingModel_List", null, ct)).ConfigureAwait(false)).ToList();

    public async Task<PostingModelDto?> GetAsync(int id, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(Command("fin.usp_PostingModel_Get", new { Id = id }, ct)).ConfigureAwait(false);
        var m = (await grid.ReadAsync<ModelRow>().ConfigureAwait(false)).SingleOrDefault();
        var variants = (await grid.ReadAsync<VariantRow>().ConfigureAwait(false)).ToList();
        var lines = (await grid.ReadAsync<LineRow>().ConfigureAwait(false)).ToLookup(l => l.VariantId);
        var keys = (await grid.ReadAsync<AccountKeyDto>().ConfigureAwait(false)).ToList();
        var documentTypes = (await grid.ReadAsync<DocumentTypeOptionDto>().ConfigureAwait(false)).ToList();
        return m is null ? null : new PostingModelDto(m.Id, m.EventType, m.Name, m.JournalCode, m.JournalName, m.IsSystem, m.IsActive,
            variants.Select(v => new PostingVariantDto(v.Id, v.Priority, v.Name, v.RequiredFlags, v.ForbiddenFlags, v.PartnerKind, v.DocumentType,
                DateOnly.FromDateTime(v.ValidFrom), v.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, v.IsActive, v.RowVersion,
                lines[v.Id].Select(l => new PostingModelLineDto(l.LineNumber, l.Component, l.FilterVatCategory, l.FilterOperationTypeCode, l.Side, l.Sign,
                    l.AccountKey, l.DefaultAccountCode, l.CopyDimensions, l.GroupBy, l.DescriptionTemplate)).ToList(), v.PreviousVariantId, v.EntryCount, v.CreatedAt,
                v.ModifiedAt)).ToList(), keys, documentTypes);
    }

    public async Task<CreatedVariant> UpdateVariantAsync(UpdatePostingVariant variant, int userId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<(int Id, byte[] RowVersion)>(Command("fin.usp_PostingModelVariant_Update", new
        {
            variant.Id, variant.Priority, Name = variant.Name.Trim(), RequiredFlags = variant.RequiredFlags?.Trim(), ForbiddenFlags = variant.ForbiddenFlags?.Trim(),
            variant.PartnerKind, DocumentType = new DbString { Value = variant.DocumentType?.Trim(), Length = 50, IsAnsi = true },
            ValidTo = variant.ValidTo?.ToDateTime(TimeOnly.MinValue), EffectiveFrom = variant.EffectiveFrom?.ToDateTime(TimeOnly.MinValue), variant.RowVersion,
            UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new CreatedVariant(row.Id, row.RowVersion);
    }

    public async Task<byte[]> SetVariantActiveAsync(int id, bool isActive, byte[] rowVersion, int userId, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<byte[]>(Command("fin.usp_PostingModelVariant_SetActive", new
        {
            Id = id, IsActive = isActive, RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);

    public Task DeleteVariantAsync(int id, byte[] rowVersion, int userId, CancellationToken ct) =>
        session.Connection.ExecuteAsync(Command("fin.usp_PostingModelVariant_Delete", new { Id = id, RowVersion = rowVersion, UserId = userId }, ct));

    public async Task<IReadOnlyList<PostingModelExportRow>> ExportAsync(CancellationToken ct) =>
        (await session.Connection.QueryAsync<PostingModelExportRow>(Command("fin.usp_PostingModel_Export", null, ct)).ConfigureAwait(false)).ToList();

    public async Task<PostingVariantDto?> VariantAsync(int id, CancellationToken ct)
    {
        var v = await session.Connection.QuerySingleOrDefaultAsync<VariantRow>(Command("fin.usp_PostingModelVariant_Get", new { Id = id }, ct)).ConfigureAwait(false);
        return v is null ? null : new PostingVariantDto(v.Id, v.Priority, v.Name, v.RequiredFlags, v.ForbiddenFlags, v.PartnerKind, v.DocumentType,
            DateOnly.FromDateTime(v.ValidFrom), v.ValidTo is { } to ? DateOnly.FromDateTime(to) : null, v.IsActive, v.RowVersion, [], v.PreviousVariantId, v.EntryCount,
            v.CreatedAt, v.ModifiedAt);
    }

    public async Task<int> CreateModelAsync(CreatePostingModel model, int userId, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<int>(Command("fin.usp_PostingModel_Create", new
        {
            EventType = new DbString { Value = model.EventType, Length = 80, IsAnsi = true }, Name = model.Name.Trim(), JournalCode = model.JournalCode.Trim(), UserId = userId,
        }, ct)).ConfigureAwait(false);

    public async Task<CreatedVariant> CreateVariantAsync(CreatePostingVariant variant, int userId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleAsync<(int Id, byte[] RowVersion)>(Command("fin.usp_PostingModelVariant_Create", new
        {
            variant.ModelId, variant.Priority, Name = variant.Name.Trim(), RequiredFlags = variant.RequiredFlags?.Trim(), ForbiddenFlags = variant.ForbiddenFlags?.Trim(),
            variant.PartnerKind, DocumentType = new DbString { Value = variant.DocumentType?.Trim(), Length = 50, IsAnsi = true }, ValidFrom = variant.ValidFrom.ToDateTime(TimeOnly.MinValue),
            ValidTo = variant.ValidTo?.ToDateTime(TimeOnly.MinValue), UserId = userId,
        }, ct)).ConfigureAwait(false);
        return new CreatedVariant(row.Id, row.RowVersion);
    }

    public async Task<byte[]> SaveLinesAsync(int variantId, IReadOnlyList<PostingModelLineInput> lines, byte[] rowVersion, int userId, CancellationToken ct) =>
        await session.Connection.QuerySingleAsync<byte[]>(Command("fin.usp_PostingModelVariant_SaveLines", new
        {
            VariantId = variantId, Lines = JsonSerializer.Serialize(lines, Json), RowVersion = rowVersion, UserId = userId,
        }, ct)).ConfigureAwait(false);

    public async Task<(string EventType, AccountingPayload Payload)?> SourceAsync(int companyId, long entryId, CancellationToken ct)
    {
        var row = await session.Connection.QuerySingleOrDefaultAsync<(string EventType, string Payload)?>(Command("fin.usp_JournalEntrySource_Get", new
        {
            CompanyId = companyId, EntryId = entryId,
        }, ct)).ConfigureAwait(false);
        return row is { } r && JsonSerializer.Deserialize<AccountingPayload>(r.Payload, Json) is { } payload ? (r.EventType, payload) : null;
    }

    private CommandDefinition Command(string name, object? parameters, CancellationToken ct) =>
        new(name, parameters, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct);

    private sealed record ModelRow(int Id, string EventType, string Name, string JournalCode, string JournalName, bool IsSystem, bool IsActive);

    private sealed record VariantRow(int Id, int Priority, string Name, string? RequiredFlags, string? ForbiddenFlags, byte? PartnerKind, string? DocumentType,
        DateTime ValidFrom, DateTime? ValidTo, bool IsActive, byte[] RowVersion, int? PreviousVariantId, long EntryCount, DateTime? CreatedAt, DateTime? ModifiedAt);

    private sealed record LineRow(int VariantId, int LineNumber, string Component, string? FilterVatCategory, string? FilterOperationTypeCode, byte Side, short Sign,
        string AccountKey, string? DefaultAccountCode, byte CopyDimensions, byte GroupBy, string? DescriptionTemplate);
}
