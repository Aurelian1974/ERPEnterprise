using System.Data;
using Dapper;
using Erp.Core.Application.Documents;
using Erp.Core.Application.Organization;
using Erp.Core.Contracts;

namespace Erp.Core.Infrastructure.Documents;

/// <summary>Configurarea tranzactiilor prin core.usp_TransactionType_List / _Save (NET-06).</summary>
public sealed class TransactionTypeAdminStore(IDbSession session) : ITransactionTypeAdminStore
{
    public async Task<TransactionsPageDto> ListAsync(int companyId, CancellationToken ct)
    {
        using var grid = await session.Connection.QueryMultipleAsync(new CommandDefinition("core.usp_TransactionType_List", new { CompanyId = companyId },
            session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
        var rows = (await grid.ReadAsync<Row>().ConfigureAwait(false)).ToList();
        var sources = (await grid.ReadAsync<SourceRow>().ConfigureAwait(false)).ToLookup(s => s.TransactionTypeId);
        var roles = (await grid.ReadAsync<RoleRow>().ConfigureAwait(false)).ToLookup(r => r.TransactionTypeId);
        var options = (await grid.ReadAsync<TransactionRoleOptionDto>().ConfigureAwait(false)).ToList();

        var transactions = rows.Select(r => new TransactionAdminDto(r.Id, r.CompanyId, r.CompanyName, r.Module, r.DocumentType, r.Behavior, false, r.Code,
            r.Name, (TransactionMode)r.Mode, r.ConsumptionGroup, r.OverTolerancePct, r.LimitsConsumption, r.AllowManualLines, r.AllowCostCenter,
            DocumentLinkSql.JsonList<string>(r.PostingFlags), r.DefaultsJson, r.Description, r.IsSystem, r.IsActive, r.SortOrder, r.CopiedFromId,
            r.CopiedFromCode, r.LinkedDocuments,
            sources[r.Id].Select(s => new TransactionSourceAdminDto(s.SourceDocumentType, s.IsPrimary, (LinkLevel)s.Level, (LinkMeasure)s.Measure,
                DocumentLinkSql.JsonList<byte>(s.AllowedStatuses), s.FilterCode, s.IsRequired)).ToList(),
            roles[r.Id].Select(x => new TransactionRoleDto(x.RoleId, x.IsDefault)).ToList(), r.CreatedAt, r.ModifiedAt, r.RowVersion)).ToList();
        return new TransactionsPageDto(transactions, [], options);
    }

    public Task<SavedEntity> SaveAsync(TransactionSaveArgs args, int userId, CancellationToken ct) =>
        session.Connection.QuerySingleAsync<SavedEntity>(new CommandDefinition("core.usp_TransactionType_Save", new
        {
            args.Id, args.CopiedFromId, args.CompanyId, Module = DocumentLinkSql.Ansi(args.Module, 10),
            DocumentType = DocumentLinkSql.Ansi(args.DocumentType, 40), Behavior = DocumentLinkSql.Ansi(args.Behavior, 60), args.Code, args.Name,
            Mode = (byte)args.Mode, ConsumptionGroup = args.ConsumptionGroup is null ? null : DocumentLinkSql.Ansi(args.ConsumptionGroup, 20),
            args.OverTolerancePct, args.LimitsConsumption, args.AllowManualLines, args.AllowCostCenter, PostingFlags = args.PostingFlagsJson,
            args.DefaultsJson, args.Description, args.IsActive, args.SortOrder, args.SourcesJson, args.RolesJson, args.UsedDocuments, args.RowVersion,
            args.ContextCompanyId, UserId = userId,
        }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct));

    private sealed record Row(int Id, int? CompanyId, string? CompanyName, string Module, string DocumentType, string Behavior, string Code, string Name,
        byte Mode, string? ConsumptionGroup, decimal OverTolerancePct, bool LimitsConsumption, bool AllowManualLines, bool AllowCostCenter,
        string? PostingFlags, string? DefaultsJson, string? Description, bool IsSystem, bool IsActive, int SortOrder, int? CopiedFromId,
        string? CopiedFromCode, int LinkedDocuments, DateTime CreatedAt, DateTime? ModifiedAt, byte[] RowVersion);

    private sealed record SourceRow(int TransactionTypeId, string SourceDocumentType, bool IsPrimary, byte Level, byte Measure, string? AllowedStatuses,
        string? FilterCode, bool IsRequired);

    private sealed record RoleRow(int TransactionTypeId, int RoleId, bool IsDefault);
}
