using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Documents;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>Comanda de generare a unui modul destinatie de test: validarea o face comportamentul comun (3.6.5), handler-ul doar intoarce numarul liniilor.</summary>
[Module("Core")]
[RequiresPermission("Core.Settings.Manage")]
public sealed record GenerateTestReceipt(int TransactionTypeId, IReadOnlyList<GenerationPick> Picks) : GenerateFromSourcesCommand<int>(TransactionTypeId, Picks);

public sealed class GenerateTestReceiptHandler : ICommandHandler<GenerateTestReceipt, int>
{
    public Task<int> Handle(GenerateTestReceipt request, CancellationToken cancellationToken) => Task.FromResult(request.Picks.Count);
}

/// <summary>
/// Ecranul Tranzactii si asistentul de generare pe SQL Server real (02.01, 3.6; pasul A0.2 din planul Achizitiilor): copierea, drepturile pe
/// roluri, implicita rolului (50048), comportamentul blocat dupa folosire (50047) si validarea comuna a comenzilor de generare (50041–50045).
/// </summary>
[Trait("Category", "Integration")]
public sealed class TransactionTypeAdminIntegrationTests(DocumentLinkDatabase database) : IClassFixture<DocumentLinkDatabase>
{
    private const string Order = "Purchasing.Order";
    private const string Receipt = "Purchasing.GoodsReceipt";
    private const string FromOrder = "GoodsReceipt.FromPurchaseOrder";
    private const string ManualReceipt = "GoodsReceipt.Manual";

    private static long nextId = 50000;

    private readonly OrderSource orders = new();
    private readonly Dictionary<int, int> usage = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Code() => "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    private ServiceProvider Services(int? userId = null, int companyId = 5)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(TransactionTypeAdminIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        var context = new FakeContext { UserId = userId ?? database.AdminId, CompanyId = companyId };
        context.Permissions.Add(CorePermissions.TransactionTypeManage);
        services.AddSingleton<ICurrentContext>(context);
        services.AddSingleton<ITransactionBehavior>(new Behavior(FromOrder, Receipt, "RECEIVE",
            [new SourceSpec(Order, true, LinkLevel.Line, LinkMeasure.Quantity, [3, 4], ["SAME_SUPPLIER"])], ["warehouse"]));
        services.AddSingleton<ITransactionBehavior>(new Behavior("GoodsReceipt.FromAdvice", Receipt, "RECEIVE",
            [new SourceSpec("Purchasing.Advice", true, LinkLevel.Line, LinkMeasure.Quantity, [], [])], []));
        services.AddSingleton<ITransactionBehavior>(new Behavior("GoodsReceipt.Return", Receipt, "RECEIVE", [], [], ForbidsTolerance: true));
        services.AddSingleton<ITransactionBehavior>(new Behavior(ManualReceipt, Receipt, null, [], []));
        services.AddSingleton<ILinkableDocumentSource>(orders);
        services.AddSingleton<ITransactionUsageProbe>(new Probe(usage));
        return services.BuildServiceProvider();
    }

    private async Task<T> Send<T>(IRequest<T> request, int? userId = null, int companyId = 5)
    {
        using var provider = Services(userId, companyId);
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private static SaveTransactionType Copy(int fromId, string code, string behavior = FromOrder, decimal tolerance = 0m, bool active = true,
        int? companyId = null, IReadOnlyList<TransactionRoleDto>? roles = null, IReadOnlyList<TransactionSourceInput>? sources = null,
        string? defaults = null) =>
        new(null, fromId, companyId, Receipt, behavior, code, $"Copie {code}", tolerance, false, true, [], defaults, null, active, 100,
            sources ?? [], roles ?? [], null);

    private async Task<TransactionAdminDto> Find(int id) =>
        (await Send(new GetTransactionTypes())).Transactions.Single(t => t.Id == id);

    private static SaveTransactionType Update(TransactionAdminDto t, string? behavior = null, decimal? tolerance = null, bool? active = null,
        IReadOnlyList<TransactionRoleDto>? roles = null, string? name = null) =>
        new(t.Id, null, t.CompanyId, t.DocumentType, behavior ?? t.Behavior, t.Code, name ?? t.Name, tolerance ?? t.OverTolerancePct, t.AllowManualLines,
            t.AllowCostCenter, t.PostingFlags, t.DefaultsJson, t.Description, active ?? t.IsActive, t.SortOrder,
            t.Sources.Select(s => new TransactionSourceInput(s.SourceDocumentType, s.AllowedStatuses, s.FilterCode)).ToList(),
            roles ?? t.Roles, t.RowVersion);

    private static async Task<ErpException> Refused<T>(Func<Task<T>> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    [Fact]
    [Trait("Criteriu", "02.04-A1-A2")]
    public async Task A_copy_keeps_the_behavior_and_sources_and_stores_its_own_tolerance_roles_and_defaults()
    {
        var standardRole = await RoleId("STANDARD");
        var code = Code().ToLowerInvariant();
        var saved = await Send(Copy(database.Types["NIR-CF"], code, tolerance: 2m, roles: [new TransactionRoleDto(standardRole, true)],
            sources: [new TransactionSourceInput(Order, [4], "SAME_SUPPLIER")], defaults: """{"warehouse":"DEP-CJ"}"""));

        var copy = await Find(saved.Id);
        Assert.Equal(code.ToUpperInvariant(), copy.Code);
        Assert.Equal((FromOrder, "RECEIVE", TransactionMode.FromSource, 2m, false), (copy.Behavior, copy.ConsumptionGroup, copy.Mode, copy.OverTolerancePct, copy.IsSystem));
        Assert.Equal("NIR-CF", copy.CopiedFromCode);
        var source = Assert.Single(copy.Sources);
        Assert.Equal((Order, true, "SAME_SUPPLIER"), (source.SourceDocumentType, source.IsPrimary, source.FilterCode));
        Assert.Equal(new byte[] { 4 }, source.AllowedStatuses.ToArray());
        Assert.Equal([new TransactionRoleDto(standardRole, true)], copy.Roles);
        Assert.Equal("""{"warehouse":"DEP-CJ"}""", copy.DefaultsJson);
        Assert.True((await Send(new GetTransactionTypes())).Behaviors.Count >= 3);

        // Dupa copiere, utilizatorul rolului vede tranzactia si o are implicita.
        await using var connection = new SqlConnection(database.ConnectionString);
        var buyer = await Send(new ListTransactionsForDocument(Receipt), database.BuyerId);
        Assert.Equal(copy.Code, Assert.Single(buyer, t => t.IsDefault).Code);
    }

    /// <summary>Tranzactia fara document sursa nu are grup de consum: se copiaza si se modifica la fel ca celelalte (R310).</summary>
    [Fact]
    [Trait("Criteriu", "02.04-A1-A2")]
    public async Task A_manual_transaction_without_a_consumption_group_is_copied_and_changed()
    {
        var saved = await Send(Copy(database.Types["NIR"], Code(), ManualReceipt));
        var copy = await Find(saved.Id);
        Assert.Equal((ManualReceipt, TransactionMode.Manual, null, "NIR"), (copy.Behavior, copy.Mode, copy.ConsumptionGroup, copy.CopiedFromCode));
        Assert.Empty(copy.Sources);

        await Send(Update(copy, active: false, name: "NIR fără comandă"));
        var after = await Find(saved.Id);
        Assert.Equal(("NIR fără comandă", false), (after.Name, after.IsActive));
    }

    [Fact]
    public async Task Validation_refuses_unknown_behaviors_foreign_defaults_tolerance_where_forbidden_and_widened_statuses()
    {
        var from = database.Types["NIR-CF"];
        Assert.Equal("CORE_VALIDATION", (await Refused(() => Send(Copy(from, Code(), "GoodsReceipt.Nope")))).Code);
        Assert.Equal("CORE_VALIDATION", (await Refused(() => Send(Copy(from, Code(), defaults: """{"currency":"EUR"}""")))).Code);
        Assert.Equal("CORE_VALIDATION", (await Refused(() => Send(Copy(from, Code(), "GoodsReceipt.Return", tolerance: 1m)))).Code);
        Assert.Equal("CORE_VALIDATION", (await Refused(() => Send(Copy(from, Code(),
            sources: [new TransactionSourceInput(Order, [1], null)])))).Code);
        Assert.Equal("CORE_VALIDATION", (await Refused(() => Send(Copy(from, Code(),
            sources: [new TransactionSourceInput(Order, null, "ALTCEVA")])))).Code);
        Assert.Equal("CORE_DUPLICATE_CODE", (await Refused(() => Send(Copy(from, "nir-cf")))).Code);
    }

    [Fact]
    public async Task A_tolerance_keeps_four_decimals_and_more_are_refused_on_the_field_instead_of_being_rounded_silently()
    {
        var from = database.Types["NIR-CF"];
        var refused = Assert.IsType<ErpValidationException>(await Refused(() => Send(Copy(from, Code(), tolerance: 2.00005m))));
        var error = Assert.Single(refused.Errors);
        Assert.Equal(nameof(SaveTransactionType.OverTolerancePct), error.Key, ignoreCase: true);
        Assert.Contains("cel mult patru zecimale", error.Value.Single(), StringComparison.Ordinal);

        var saved = await Send(Copy(from, Code(), tolerance: 2.1234m));
        Assert.Equal(2.1234m, (await Find(saved.Id)).OverTolerancePct);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A2")]
    public async Task The_behavior_changes_only_before_the_first_use_and_is_refused_after_it()
    {
        var unused = await Send(Copy(database.Types["NIR-CF"], Code()));
        var changed = await Send(Update(await Find(unused.Id), behavior: "GoodsReceipt.FromAdvice"));
        Assert.Equal("GoodsReceipt.FromAdvice", (await Find(changed.Id)).Behavior);

        // O legatura din Nucleu sau un document al modulului (proba) inseamna „folosita”.
        var linked = await Send(Copy(database.Types["NIR-CF"], Code()));
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            await connection.ExecuteAsync("""
                INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType,
                    DestDocumentId, DestLineId, TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
                VALUES (5, 'purch', 'Purchasing.Order', @Doc, @Doc, 'purch', 'Purchasing.GoodsReceipt', @Doc, @Doc, @Id, 'RECEIVE', 10, 2, 1)
                """, new { Doc = Interlocked.Increment(ref nextId), Id = linked.Id });
        }

        var used = await Find(linked.Id);
        Assert.Equal(1, used.UsedDocuments);
        Assert.Equal("CORE_TRANSACTION_BEHAVIOR_LOCKED", (await Refused(() => Send(Update(used, behavior: "GoodsReceipt.FromAdvice")))).Code);
        await Send(Update(used, tolerance: 1m, name: "Alta denumire"));
        Assert.Equal(("Alta denumire", 1m), ((await Find(linked.Id)).Name, (await Find(linked.Id)).OverTolerancePct));

        var probed = await Send(Copy(database.Types["NIR-CF"], Code()));
        usage[probed.Id] = 14;
        Assert.Equal(14, (await Find(probed.Id)).UsedDocuments);
        var probedDto = await Find(probed.Id);
        Assert.Equal("CORE_TRANSACTION_BEHAVIOR_LOCKED", (await Refused(() => Send(Update(probedDto, behavior: "GoodsReceipt.FromAdvice")))).Code);
    }

    [Fact]
    [Trait("Criteriu", "02.04-A1-A2")]
    public async Task A_role_has_at_most_one_active_default_per_document_type()
    {
        var role = await RoleId("NOMENCLATOARE");
        var other = new TransactionRoleDto(role, true);
        var first = await Send(Copy(database.Types["NIR-CF"], Code(), roles: [other], companyId: 5));
        var second = Copy(database.Types["NIR-CF"], Code(), roles: [other], companyId: 5);

        Assert.Equal("CORE_TRANSACTION_DEFAULT_DUPLICATE", (await Refused(() => Send(second))).Code);
        // Alta firma, o tranzactie inactiva sau una fara implicita nu se bat cu prima.
        await Send(Copy(database.Types["NIR-CF"], Code(), roles: [other], companyId: 6), companyId: 6);
        await Send(second with { IsActive = false });
        await Send(Copy(database.Types["NIR-CF"], Code(), roles: [other with { IsDefault = false }], companyId: 5));
        // Prima isi poate muta implicita pe alta tranzactie dupa ce o pierde.
        var firstDto = await Find(first.Id);
        await Send(Update(firstDto, roles: [other with { IsDefault = false }]));
        await Send(Copy(database.Types["NIR-CF"], Code(), roles: [other], companyId: 5));
    }

    [Fact]
    public async Task A_transaction_of_another_company_is_neither_created_nor_changed_from_the_current_one()
    {
        var foreign = await Send(Copy(database.Types["NIR-CF"], Code(), companyId: 6), companyId: 6);
        var dto = (await Send(new GetTransactionTypes(), companyId: 6)).Transactions.Single(t => t.Id == foreign.Id);

        Assert.Equal("CORE_FORBIDDEN", (await Refused(() => Send(Copy(database.Types["NIR-CF"], Code(), companyId: 6)))).Code);
        // Mutata pe „toate firmele” sau copiata din firma 5: tranzactia firmei 6 nu exista pentru firma 5.
        Assert.Equal("CORE_ENTITY_NOT_FOUND", (await Refused(() => Send(Update(dto, name: "Preluata") with { CompanyId = null }))).Code);
        Assert.Equal("CORE_ENTITY_NOT_FOUND", (await Refused(() => Send(Copy(foreign.Id, Code())))).Code);
        Assert.DoesNotContain((await Send(new GetTransactionTypes())).Transactions, t => t.Id == foreign.Id);
    }

    [Fact]
    public async Task A_shipped_transaction_changes_only_its_name_roles_and_activity()
    {
        var nirCf = await Find(database.Types["NIR-CF"]);
        Assert.Equal("CORE_TRANSACTION_BEHAVIOR_LOCKED", (await Refused(() => Send(Update(nirCf, behavior: "GoodsReceipt.FromAdvice")))).Code);
        await Send(Update(nirCf, tolerance: 7m, name: "NIR din comandă (redenumit)"));
        var after = await Find(nirCf.Id);
        Assert.Equal(("NIR din comandă (redenumit)", 0m, nirCf.Behavior), (after.Name, after.OverTolerancePct, after.Behavior));
        Assert.Equal(nirCf.Sources.Select(s => s.SourceDocumentType), after.Sources.Select(s => s.SourceDocumentType));
        await Send(Update(after, name: nirCf.Name));
    }

    [Fact]
    public async Task Saving_needs_the_current_version()
    {
        var saved = await Send(Copy(database.Types["NIR-CF"], Code()));
        var stale = Update(await Find(saved.Id));
        await Send(stale with { Name = "Prima salvare" });
        Assert.Equal("CORE_CONCURRENCY_CONFLICT", (await Refused(() => Send(stale with { Name = "A doua" }))).Code);
    }

    [Fact]
    [Trait("Regula", "SP-27")]
    public async Task A_save_that_cannot_get_the_document_type_lock_is_refused_instead_of_running_unserialized()
    {
        // sp_getapplock anunta expirarea prin codul de retur: alta sesiune tine blocarea tipului de document peste cele 10 secunde de asteptare.
        await using var holder = new SqlConnection(database.ConnectionString);
        await holder.OpenAsync(Ct);
        await using var transaction = await holder.BeginTransactionAsync(Ct);
        await holder.ExecuteAsync("EXEC sys.sp_getapplock @Resource = @Resource, @LockMode = N'Exclusive', @LockOwner = N'Transaction';",
            new { Resource = $"TXTYPE:{Receipt}" }, transaction);

        Assert.Equal("CORE_CONCURRENCY_CONFLICT", (await Refused(() => Send(Copy(database.Types["NIR-CF"], Code())))).Code);

        await transaction.RollbackAsync(Ct);
        await Send(Copy(database.Types["NIR-CF"], Code()));
    }

    // ---- Validarea comuna a comenzilor de generare (3.6.5) ----

    private (long OrderId, long LineId) NewOrder(byte status = 4, decimal qty = 3840m)
    {
        var (orderId, lineId) = (Interlocked.Increment(ref nextId), Interlocked.Increment(ref nextId));
        orders.Add(5, new SourceLineRow(orderId, lineId, status, qty, qty * 1.21m, qty * 1.21m, "APA05 Apă minerală 0,5 L", "buc"));
        return (orderId, lineId);
    }

    private async Task Consume(long orderId, long lineId, decimal qty, int transactionId)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        await connection.ExecuteAsync("""
            INSERT INTO core.DocumentLink (CompanyId, SourceModule, SourceDocumentType, SourceDocumentId, SourceLineId, DestModule, DestDocumentType,
                DestDocumentId, DestLineId, TransactionTypeId, ConsumptionGroup, Qty, State, CreatedBy)
            VALUES (5, 'purch', 'Purchasing.Order', @OrderId, @LineId, 'purch', 'Purchasing.GoodsReceipt', @Dest, @Dest, @Id, 'RECEIVE', @Qty, 2, 1)
            """, new { OrderId = orderId, LineId = lineId, Dest = Interlocked.Increment(ref nextId), Id = transactionId, Qty = qty });
    }

    private static GenerateTestReceipt Generate(int transactionId, long orderId, long lineId, decimal qty, string type = Order) =>
        new(transactionId, [new GenerationPick(type, orderId, lineId, qty, null, null)]);

    [Fact]
    [Trait("Criteriu", "02.04-A1-A3")]
    public async Task The_generation_command_is_validated_against_the_transaction_sources_states_and_tolerance()
    {
        var (orderId, lineId) = NewOrder();
        await Consume(orderId, lineId, 1920m, database.Types["NIR-CF"]);   // NIR 4486

        Assert.Equal(1, await Send(Generate(database.Types["NIR-CF"], orderId, lineId, 1920m), database.BuyerId));
        Assert.Equal("CORE_LINK_QTY_EXCEEDED", (await Refused(() => Send(Generate(database.Types["NIR-CF"], orderId, lineId, 1932m), database.BuyerId))).Code);
        Assert.Equal(1, await Send(Generate(database.Types["NIR-CF-PAL"], orderId, lineId, 1932m), database.BuyerId));   // +12 in toleranta de 2 %
        Assert.Equal("CORE_LINK_QTY_EXCEEDED", (await Refused(() => Send(Generate(database.Types["NIR-CF-PAL"], orderId, lineId, 1997m), database.BuyerId))).Code);

        // Doua randuri pe aceeasi linie se aduna.
        var twice = new GenerateTestReceipt(database.Types["NIR-CF"], [new GenerationPick(Order, orderId, lineId, 1000m, null, null),
            new GenerationPick(Order, orderId, lineId, 1000m, null, null)]);
        Assert.Equal("CORE_LINK_QTY_EXCEEDED", (await Refused(() => Send(twice, database.BuyerId))).Code);
    }

    [Fact]
    public async Task The_generation_command_refuses_inactive_forbidden_and_wrongly_sourced_transactions()
    {
        var (orderId, lineId) = NewOrder();
        var draftOrder = NewOrder(status: 1);
        var inactive = await Send(Copy(database.Types["NIR-CF"], Code(), active: false));

        Assert.Equal("CORE_TRANSACTION_TYPE_INACTIVE", (await Refused(() => Send(Generate(inactive.Id, orderId, lineId, 10m), database.BuyerId))).Code);
        Assert.Equal("CORE_TRANSACTION_TYPE_INACTIVE", (await Refused(() => Send(Generate(database.Types["NIR-F6"], orderId, lineId, 10m), database.BuyerId))).Code);
        Assert.Equal("CORE_TRANSACTION_NOT_ALLOWED", (await Refused(() => Send(Generate(database.Types["NIR-RESTR"], orderId, lineId, 10m), database.BuyerId))).Code);
        Assert.Equal("CORE_SOURCE_TYPE_NOT_ALLOWED", (await Refused(() => Send(Generate(database.Types["NIR-CF"], orderId, lineId, 10m, "Purchasing.Advice"),
            database.BuyerId))).Code);
        Assert.Equal("CORE_SOURCE_STATUS_INVALID", (await Refused(() => Send(Generate(database.Types["NIR-CF"], draftOrder.OrderId, draftOrder.LineId, 10m),
            database.BuyerId))).Code);
        Assert.Equal("CORE_SOURCE_TYPE_NOT_ALLOWED", (await Refused(() => Send(Generate(database.Types["NIR"], orderId, lineId, 10m), database.BuyerId))).Code);
        Assert.Equal("CORE_INVALID_REFERENCE", (await Refused(() => Send(Generate(database.Types["NIR-CF"], orderId, lineId, 0m), database.BuyerId))).Code);
        Assert.Equal("CORE_INVALID_REFERENCE", (await Refused(() => Send(Generate(database.Types["NIR-CF"], orderId, 999999999, 10m), database.BuyerId))).Code);
        Assert.Equal(1, await Send(Generate(database.Types["NIR-RESTR"], orderId, lineId, 10m), database.AuditorId));
    }

    [Fact]
    public async Task The_wizard_queries_list_the_transactions_find_the_sources_and_show_what_is_left_with_the_tolerance()
    {
        var (orderId, lineId) = NewOrder();
        await Consume(orderId, lineId, 1920m, database.Types["NIR-CF"]);

        var transactions = await Send(new ListTransactionsForDocument(Receipt), database.BuyerId);
        Assert.Contains(transactions, t => t.Code == "NIR-CF-PAL");
        var chosen = await Send(new GetTransactionForGeneration(database.Types["NIR-CF-PAL"]), database.BuyerId);
        Assert.Equal(Order, Assert.Single(chosen.Sources).SourceDocumentType);

        var lines = await Send(new GetGenerationLines(chosen.Id, Order, [orderId]), database.BuyerId);
        var line = Assert.Single(lines);
        Assert.Equal((3840m, 1920m, 0m, 1920m, 1996.8m, 2m), (line.Total, line.Consumed, line.InDraft, line.Available, line.MaxTakeable, line.OverTolerancePct));
        Assert.Equal(("APA05 Apă minerală 0,5 L", "buc"), (line.Label, line.Unit));

        // Un document in alta stare decat cele permise nu apare in asistent.
        var draft = NewOrder(status: 1);
        Assert.Empty(await Send(new GetGenerationLines(chosen.Id, Order, [draft.OrderId]), database.BuyerId));
        var found = await Send(new FindGenerationSources(chosen.Id, Order, PartnerId: 7), database.BuyerId);
        Assert.Equal(("RECEIVE", 7), (orders.LastQuery!.ConsumptionGroup, orders.LastQuery.PartnerId));
        Assert.Equal(new byte[] { 3, 4 }, orders.LastQuery.Statuses.ToArray());
        Assert.Single(found);
        Assert.Equal("CORE_TRANSACTION_NOT_ALLOWED", (await Refused(() => Send(new GetGenerationLines(database.Types["NIR-RESTR"], Order, [orderId]),
            database.BuyerId))).Code);
    }

    private async Task<int> RoleId(string code)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("SELECT Id FROM core.Role WHERE Code = @Code", new { Code = code });
    }

    private sealed record Behavior(string BehaviorCode, string Type, string? Group, IReadOnlyList<SourceSpec> SourceSpecs, IReadOnlyList<string> Defaults,
        bool ForbidsTolerance = false) : ITransactionBehavior
    {
        public string Module => "purch";

        public string DocumentType => Type;

        string ITransactionBehavior.Behavior => BehaviorCode;

        public TransactionMode Mode => Group is null ? TransactionMode.Manual : TransactionMode.FromSource;

        public string? ConsumptionGroup => Group;

        public IReadOnlyList<SourceSpec> Sources => SourceSpecs;

        public IReadOnlyList<string> AllowedDefaults => Defaults;

        public bool LimitsConsumption => true;
    }

    private sealed class Probe(Dictionary<int, int> counts) : ITransactionUsageProbe
    {
        public Task<int> CountDocumentsAsync(int transactionTypeId, CancellationToken ct) => Task.FromResult(counts.GetValueOrDefault(transactionTypeId));
    }

    private sealed class OrderSource : ILinkableDocumentSource
    {
        private readonly List<(int CompanyId, SourceLineRow Row)> lines = [];

        public SourceQuery? LastQuery { get; private set; }

        public string Module => "purch";

        public string DocumentType => Order;

        public void Add(int companyId, SourceLineRow row)
        {
            lock (lines)
            {
                lines.Add((companyId, row));
            }
        }

        public Task<IReadOnlyList<SourceDocumentRow>> FindAvailableAsync(SourceQuery query, CancellationToken ct)
        {
            LastQuery = query;
            return Task.FromResult<IReadOnlyList<SourceDocumentRow>>([new SourceDocumentRow(1, "CF 2280", new DateOnly(2026, 11, 18), 4, query.PartnerId, null, "RON")]);
        }

        public Task<IReadOnlyList<SourceLineRow>> GetLinesAsync(int companyId, IReadOnlyCollection<long> documentIds, CancellationToken ct)
        {
            lock (lines)
            {
                return Task.FromResult<IReadOnlyList<SourceLineRow>>(
                    lines.Where(l => l.CompanyId == companyId && documentIds.Contains(l.Row.DocumentId)).Select(l => l.Row).ToList());
            }
        }
    }
}
