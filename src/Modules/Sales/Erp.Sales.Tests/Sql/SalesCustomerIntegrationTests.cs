using Microsoft.Extensions.DependencyInjection;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.Agents;
using Erp.Sales.Application.Catalog;
using Erp.Sales.Application.Customers;
using Erp.Sales.Application.Nomenclatures;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests.Sql;

/// <summary>Conditiile clientului, punctele de livrare, catalogul, agentii, zonele si portofoliile pe baza reala (02.03, V1.2).</summary>
[Trait("Category", "Integration")]
public sealed class SalesCustomerIntegrationTests(SalesDatabase database) : SalesTestBase(database), IClassFixture<SalesDatabase>
{
    private static readonly DateOnly Today = SalesDays.Today(TimeProvider.System);

    private Task<int> GroupId(string code) => Query<int>("SELECT Id FROM sales.CustomerGroup WHERE CodeKey = @Code", new { Code = code });

    private static SaveCustomerTerms Terms(int partnerId, int groupId, byte[]? rowVersion = null) => new(partnerId, groupId, null, "RON", null, null, null, null,
        null, false, null, null, null, null, null, InvoiceGrouping.PerDeliveryNote, false, false, false, true, true, 5, null, null, null, null, null, null, null,
        null, null, null, null, null, false, null, null, rowVersion);

    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

    private Task MergePartners(int kept, int merged) =>
        InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Sales.Infrastructure.Events.MergePartnerSales>(services)
            .HandleAsync(new PartenerUnificat(kept, merged) { CompanyId = Database.CompanyId, MergedBy = 1 }, Ct));

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    public async Task Merging_partners_moves_the_terms_only_where_the_kept_partner_has_none_and_drops_the_payer_that_becomes_the_customer()
    {
        var group = await GroupId("RETAIL");
        var kept = await Database.CreatePartner("Pastrat Conditii SRL");
        var merged = await Database.CreatePartner("Unit Conditii SRL");
        await Send(Terms(merged, group) with { PayerPartnerId = kept, PaymentTermDays = 40 });

        await MergePartners(kept, merged);
        var moved = await Send(new GetCustomerTerms(kept));
        Assert.Equal(((short?)40, (int?)null), (moved.PaymentTermDays, moved.PayerPartnerId));
        Assert.Equal(0, await Query<int>("SELECT COUNT(*) FROM sales.CustomerTerms WHERE PartnerId = @M", new { M = merged }));

        // Ambii au conditii: raman ale pastratului; ale celui unit raman pe el (inactiv). A doua rulare nu schimba nimic.
        var other = await Database.CreatePartner("Alt Unit SRL");
        await Send(Terms(other, group) with { PaymentTermDays = 10 });
        await MergePartners(kept, other);
        await MergePartners(kept, other);
        Assert.Equal((short?)40, (await Send(new GetCustomerTerms(kept))).PaymentTermDays);
        Assert.Equal((short?)10, (await Send(new GetCustomerTerms(other))).PaymentTermDays);
    }

    /// <summary>R151 (SQL-16c): unificarea cauta prin filtrul pe firme, deci randurile celorlalte firme trec si ele.</summary>
    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    [Trait("Criteriu", "R151")]
    public async Task Merging_partners_and_items_moves_the_open_rows_of_every_company()
    {
        var (kept, merged) = (await Database.CreatePartner("Pastrat R151 SRL"), await Database.CreatePartner("Unit R151 SRL"));
        var (keptVariant, mergedVariant) = ((await NewVariant()).VariantId, (await NewVariant()).VariantId);
        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            await Query<int>("""
                INSERT INTO sales.OrderImportProfile (CompanyId, Code, Name, PartnerId, ColumnsJson, CreatedBy) VALUES (@C, @Code, @Code, @M, N'{}', 1);
                INSERT INTO sales.RebateAgreement (CompanyId, Code, Name, PartnerId, PeriodKind, Basis, ValidFrom, ValidTo, Status, CreatedBy)
                VALUES (@C, @Code, @Code, @M, 1, 1, @Day, @Day, 2, 1), (@C, @Code + N'F', @Code, @M, 1, 1, @Day, @Day, 3, 1);
                INSERT INTO sales.DiscountRule (CompanyId, Code, Name, Kind, Level, Calc, BuyQty, FreeQty, FreeItemVariantId, FreeGoodsVatTreatment, DocumentTypes, ValidFrom, CreatedBy)
                VALUES (@C, @Code, @Code, 1, 1, 4, 10, 1, @V, 1, 31, @Day, 1);
                SELECT 1;
                """, new { C = company, Code = Unique("R"), M = merged, V = mergedVariant, Day = Today });
        }

        await MergePartners(kept, merged);
        var (keptItem, mergedItem) = (await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = keptVariant }),
            await Query<int>("SELECT ItemId FROM core.ItemVariant WHERE Id = @Id", new { Id = mergedVariant }));
        await InTransaction(services => ActivatorUtilities.CreateInstance<Erp.Sales.Infrastructure.Events.MergeItemSales>(services)
            .HandleAsync(new ArticolUnificat(keptItem, mergedItem) { MergedBy = 1 }, Ct));

        foreach (var company in new[] { Database.CompanyId, Database.OtherCompanyId })
        {
            Assert.Equal(kept, await Query<int>("SELECT PartnerId FROM sales.OrderImportProfile WHERE CompanyId = @C AND PartnerId IN (@K, @M)", new { C = company, K = kept, M = merged }));
            Assert.Equal([(kept, (byte)2), (merged, (byte)3)], await QueryList<(int, byte)>(
                "SELECT PartnerId, Status FROM sales.RebateAgreement WHERE CompanyId = @C AND PartnerId IN (@K, @M) ORDER BY Status", new { C = company, K = kept, M = merged }));
            Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM sales.DiscountRule WHERE CompanyId = @C AND FreeItemVariantId = @V", new { C = company, V = keptVariant }));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.01-N5.4")]
    [Trait("Criteriu", "R204")]
    public async Task Merging_customers_moves_the_company_block_of_the_merged_one_onto_the_unblocked_kept_one()
    {
        // R204: blocarea pe firma a celui unit trece pe pastratul neblocat, cu motivul ei; celelalte conditii raman ale pastratului.
        var group = await GroupId("RETAIL");
        var kept = await Database.CreatePartner("Pastrat Neblocat SRL");
        await Send(Terms(kept, group) with { PaymentTermDays = 40 });
        Task<byte[]> Version() =>
            Query<byte[]>("SELECT RowVersion FROM sales.CustomerTerms WHERE CompanyId = @C AND PartnerId = @P", new { C = Database.CompanyId, P = kept });
        Task<(bool Blocked, string? Reason)> Block(int partner) =>
            Query<(bool, string?)>("SELECT IsBlocked, BlockReason FROM sales.CustomerTerms WHERE CompanyId = @C AND PartnerId = @P", new { C = Database.CompanyId, P = partner });
        Assert.Equal((false, (string?)null), await Block(kept));
        var blocked = await Database.CreatePartner("Unit Blocat SRL");
        await Send(Terms(blocked, group) with { PaymentTermDays = 15 });
        await Query<int>("UPDATE sales.CustomerTerms SET IsBlocked = 1, BlockReason = N'Rău platnic' WHERE PartnerId = @P; SELECT 1;", new { P = blocked });
        await MergePartners(kept, blocked);
        var afterFirst = await Version();
        // A doua rulare (consumator idempotent) nu mai atinge randul pastratului.
        await MergePartners(kept, blocked);
        Assert.Equal(afterFirst, await Version());
        Assert.Equal((true, "Rău platnic"), await Block(kept));
        Assert.Equal((short?)40, (await Send(new GetCustomerTerms(kept))).PaymentTermDays);

        // Pastratul deja blocat isi pastreaza motivul.
        var second = await Database.CreatePartner("Alt Blocat SRL");
        await Send(Terms(second, group));
        await Query<int>("UPDATE sales.CustomerTerms SET IsBlocked = 1, BlockReason = N'Alt motiv' WHERE PartnerId = @P; SELECT 1;", new { P = second });
        await MergePartners(kept, second);
        Assert.Equal((true, "Rău platnic"), await Block(kept));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A10")]
    public async Task A_customer_without_terms_gets_the_company_defaults_and_the_first_save_creates_the_row()
    {
        var partner = await Database.CreatePartner("Client nou SRL");
        var empty = await Send(new GetCustomerTerms(partner));
        Assert.Null(empty.RowVersion);
        Assert.Equal((CreditCheckMode.Block, (short)30, (short)30, "RON"),
            (empty.EffectiveCreditCheckMode, empty.EffectivePaymentTermDays, empty.EffectiveOverdueBlockDays, empty.CurrencyCode));
        Assert.Equal(await Query<int>("SELECT Id FROM core.PaymentMethod WHERE CodeKey = N'OP'"), empty.EffectivePaymentMethodId);

        var saved = await Send(new SaveCustomerTerms(partner, await GroupId("HORECA"), null, "ron", 75, null, 10000m, null, null, false, null, null, null, null,
            null, InvoiceGrouping.Weekly, true, false, false, true, true, 3, null, null, null, null, null, null, null, null, null, null, null, null, false, null,
            null, null));
        Assert.Single(saved.Warnings);
        Assert.Contains("Legea 72/2013", saved.Warnings[0]);

        var read = await Send(new GetCustomerTerms(partner));
        Assert.Equal(((short?)75, InvoiceGrouping.Weekly, (byte)3, 10000m), (read.PaymentTermDays, read.InvoiceGrouping, read.ReservationPriority, read.CreditLimitAmount));

        // A doua „prima salvare” (fara versiune) e o modificare concurenta.
        var horeca = await GroupId("HORECA");
        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(Terms(partner, horeca)));
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", stale.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A10")]
    public async Task Effective_terms_follow_the_customer_then_the_group_then_the_company()
    {
        // Grupa noua cu termen 45 de zile si avertizare la credit; clientul fara termen propriu o mosteneste, clientul „doar plata pe loc” are 0.
        var group = await Send(new SaveSalesNomenclature(SalesNomenclatureKind.CustomerGroup, null, Unique("G"), "Grupă test", true, PaymentTermDays: 45,
            CreditCheckMode: CreditCheckMode.Warn));
        var partner = await Database.CreatePartner("Client grupă SRL");
        await Send(Terms(partner, group.Id));
        var effective = await InScope<ICustomerTermsProvider, EffectiveCustomerTerms>(p => p.GetEffectiveAsync(Database.CompanyId, partner, Ct));
        Assert.Equal(((short)45, CreditCheckMode.Warn, true), (effective.PaymentTermDays, effective.CreditCheckMode, effective.HasTerms));

        var cash = await Database.CreatePartner("Client numerar SRL");
        await Send(Terms(cash, group.Id) with { CashOnly = true, PaymentTermDays = 20, CreditCheckMode = CreditCheckMode.None });
        var cashTerms = await Send(new GetCustomerTerms(cash));
        Assert.Equal(((short)0, CreditCheckMode.None), (cashTerms.EffectivePaymentTermDays, cashTerms.EffectiveCreditCheckMode));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A10")]
    public async Task Terms_are_refused_for_a_supplier_a_wrong_payer_and_blocking_needs_its_own_right_and_a_reason()
    {
        var supplier = await Assert.ThrowsAsync<ErpException>(async () => await Send(Terms(Database.SupplierId, await GroupId("RETAIL"))));
        Assert.Equal("SALES_PARTNER_NOT_CUSTOMER", supplier.Code);

        var head = await Database.CreatePartner("Centrala SRL");
        var store = await Database.CreatePartner("Magazin SRL");
        var group = await GroupId("RETAIL");
        await Send(Terms(store, group) with { PayerPartnerId = head });
        // Centrala e platitor pentru altii: nu primeste ea insasi platitor; nici un furnizor nu poate fi platitor.
        var chain = await Assert.ThrowsAsync<ErpException>(() => Send(Terms(head, group) with { PayerPartnerId = store }));
        Assert.Equal("SALES_PAYER_INVALID", chain.Code);
        var notCustomer = await Assert.ThrowsAsync<ErpException>(async () => await Send(Terms(await Database.CreatePartner("Altul SRL"), group)
            with { PayerPartnerId = Database.SupplierId }));
        Assert.Equal("SALES_PAYER_INVALID", notCustomer.Code);

        var blocked = await Database.CreatePartner("Litigiu SRL");
        Permissions.Remove(SalesPermissions.CustomerBlock);
        var forbidden = await Assert.ThrowsAsync<ErpException>(() => Send(Terms(blocked, group) with { IsBlocked = true, BlockReason = "Litigiu" }));
        Assert.Equal(ErpErrorKind.Forbidden, forbidden.Kind);
        Permissions.Add(SalesPermissions.CustomerBlock);
        await Assert.ThrowsAsync<ErpValidationException>(() => Send(Terms(blocked, group) with { IsBlocked = true }));
        await Send(Terms(blocked, group) with { IsBlocked = true, BlockReason = "Litigiu in instanta" });
        var events = await QueryList<string>("SELECT EventType FROM core.Outbox WHERE CompanyId = @CompanyId AND Payload LIKE N'%Litigiu%'",
            new { Database.CompanyId });
        Assert.Contains(events, e => e.Contains(nameof(ClientBlocat), StringComparison.Ordinal));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A11")]
    public async Task Delivery_points_are_delivery_addresses_of_the_customer_with_a_single_default()
    {
        var partner = await Database.CreatePartner("Mega Retail SRL");
        var cluj = await NewAddress(partner, "DELIVERY", "5940000123457");
        var iasi = await NewAddress(partner, "DELIVERY", null);
        var billing = await NewAddress(partner, "BILLING", null);

        var invalid = await Assert.ThrowsAsync<ErpException>(() => Send(Point(partner, billing, "MR-SEDIU", true)));
        Assert.Equal("SALES_DELIVERY_POINT_INVALID", invalid.Code);
        var foreign = await Assert.ThrowsAsync<ErpException>(async () => await Send(Point(await Database.CreatePartner("Alt client SRL"), cluj, "X", false)));
        Assert.Equal("SALES_DELIVERY_POINT_INVALID", foreign.Code);

        await Send(Point(partner, cluj, "MR-CJ-07", true));
        await Send(Point(partner, iasi, "MR-IS-02", true));
        var points = await Send(new GetDeliveryPoints(partner));
        Assert.Equal(2, points.Count);
        Assert.Equal("MR-IS-02", points.Single(p => p.IsDefault).Code);
        Assert.Equal("5940000123457", points.Single(p => p.Code == "MR-CJ-07").Gln);

        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(Point(partner, cluj, "MR-CJ-08", false)));
        Assert.Equal("SALES_CODE_DUPLICATE", duplicate.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A16")]
    public async Task Zones_and_agent_hierarchies_have_at_most_three_levels_and_agents_need_a_user_of_the_company()
    {
        var region = await Send(new SaveSalesZone(null, Unique("R"), "Transilvania", null, null, true, null));
        var county = await Send(new SaveSalesZone(null, Unique("J"), "Cluj", region.Id, "CJ", true, null));
        var sector = await Send(new SaveSalesZone(null, Unique("S"), "Cluj Mărăști", county.Id, null, true, null));
        var deep = await Assert.ThrowsAsync<ErpException>(() => Send(new SaveSalesZone(null, Unique("T"), "Traseu", sector.Id, null, true, null)));
        Assert.Equal("SALES_INVALID_DATA", deep.Code);
        var zones = await Send(new GetSalesZones());
        Assert.Equal((byte)3, zones.Single(z => z.Id == sector.Id).Level);

        var stranger = await Assert.ThrowsAsync<ErpException>(async () => await Send(Agent(Unique("A"), await NewUserWithoutAccess())));
        Assert.Equal("SALES_INVALID_REFERENCE", stranger.Code);

        var chiefUser = await Database.CreateUser("Șef", "SEF_VANZARI");
        var chief = await Send(Agent(Unique("A"), chiefUser));
        var lead = await Send(Agent(Unique("A"), await Database.CreateUser("Lider", "AGENT_VANZARI")) with { ManagerAgentId = chief.Id });
        var agentUser = await Database.CreateUser("Agent", "AGENT_VANZARI");
        var agent = await Send(Agent(Unique("A"), agentUser) with { ManagerAgentId = lead.Id });
        var twice = await Assert.ThrowsAsync<ErpException>(() => Send(Agent(Unique("A"), agentUser)));
        Assert.Equal("SALES_INVALID_DATA", twice.Code);
        var fourth = await Assert.ThrowsAsync<ErpException>(async () => await Send(Agent(Unique("A"), await Database.CreateUser("Nou", "AGENT_VANZARI"))
            with { ManagerAgentId = agent.Id }));
        Assert.Equal("SALES_INVALID_DATA", fourth.Code);
        var agents = await Send(new GetSalesAgents());
        var chiefRow = agents.Single(a => a.Id == chief.Id);
        var cycle = await Assert.ThrowsAsync<ErpException>(() => Send(Agent(chiefRow.Code, chiefUser) with { Id = chief.Id, ManagerAgentId = agent.Id, RowVersion = chiefRow.RowVersion }));
        Assert.Equal("SALES_INVALID_DATA", cycle.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A16")]
    public async Task An_agent_is_changed_with_its_current_version_and_a_missing_agent_is_refused()
    {
        var user = await Database.CreateUser("Modificat", "AGENT_VANZARI");
        var code = Unique("A");
        var created = await Send(Agent(code, user));

        var changed = await Send(Agent(code, user) with { Id = created.Id, Name = "Agent redenumit", RowVersion = created.RowVersion });
        Assert.Equal(created.Id, changed.Id);
        Assert.False(created.RowVersion.AsSpan().SequenceEqual(changed.RowVersion));
        Assert.Equal("Agent redenumit", (await Send(new GetSalesAgents())).Single(a => a.Id == created.Id).Name);

        var stale = await Assert.ThrowsAsync<ErpException>(() => Send(Agent(code, user) with { Id = created.Id, RowVersion = created.RowVersion }));
        Assert.Equal("SALES_CONCURRENCY_CONFLICT", stale.Code);

        var otherUser = await Database.CreateUser("Fără agent", "AGENT_VANZARI");
        var missing = await Assert.ThrowsAsync<ErpException>(() => Send(Agent(Unique("A"), otherUser) with { Id = int.MaxValue, RowVersion = changed.RowVersion }));
        Assert.Equal("SALES_NOT_FOUND", missing.Code);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A16")]
    public async Task The_proposed_agent_follows_the_user_the_customer_the_zone_tree_and_the_group_with_the_substitute_handling()
    {
        var group = await Send(new SaveSalesNomenclature(SalesNomenclatureKind.CustomerGroup, null, Unique("G"), "Grupă agenți", true));
        var region = await Send(new SaveSalesZone(null, Unique("R"), "Moldova", null, null, true, null));
        var county = await Send(new SaveSalesZone(null, Unique("J"), "Iași", region.Id, "IS", true, null));
        var groupAgent = await Send(Agent(Unique("A"), await Database.CreateUser("Grupă", "AGENT_VANZARI")));
        var zoneAgent = await Send(Agent(Unique("A"), await Database.CreateUser("Zonă", "AGENT_VANZARI")));
        var ownerUser = await Database.CreateUser("Titular", "AGENT_VANZARI");
        var owner = await Send(Agent(Unique("A"), ownerUser));
        var substitute = await Send(Agent(Unique("A"), await Database.CreateUser("Înlocuitor", "AGENT_VANZARI")));
        var callerUser = await Database.CreateUser("Telesales", "TELESALES");
        var caller = await Send(Agent(Unique("A"), callerUser) with { AgentKind = AgentKind.Telesales });

        var partner = await Database.CreatePartner("Client agenți SRL");
        await Send(Terms(partner, group.Id) with { SalesZoneId = county.Id });
        await Send(Portfolio(groupAgent.Id, customerGroupId: group.Id));
        Assert.Equal((groupAgent.Id, AgentProposalSource.CustomerGroup), Pick(await Send(new GetAgentProposal(partner))));

        // Zona-parinte (regiunea) bate grupa; clientul bate zona.
        await Send(Portfolio(zoneAgent.Id, zoneId: region.Id));
        Assert.Equal((zoneAgent.Id, AgentProposalSource.Zone), Pick(await Send(new GetAgentProposal(partner))));
        await Send(Portfolio(owner.Id, partnerId: partner) with { SubstituteAgentId = substitute.Id, SubstituteFrom = Today.AddDays(-1), SubstituteTo = Today.AddDays(5) });
        var proposal = await Send(new GetAgentProposal(partner));
        Assert.Equal((owner.Id, substitute.Id, AgentProposalSource.Customer), (proposal.AgentId, proposal.HandledByAgentId, proposal.Source));
        Assert.Equal(owner.Id, (await Send(new GetCustomerTerms(partner))).SalesAgentId);

        // Al doilea principal pe client, in aceeasi perioada: refuzat; agentul utilizatorului cu clientul in portofoliu (secundar) e propus primul.
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(Portfolio(caller.Id, partnerId: partner)));
        Assert.Equal("SALES_AGENT_PRIMARY_DUPLICATE", duplicate.Code);
        await Send(Portfolio(caller.Id, partnerId: partner) with { IsPrimary = false });
        Assert.Equal((caller.Id, AgentProposalSource.CurrentUser), Pick(await Send(new GetAgentProposal(partner), userId: callerUser)));
        Assert.Equal((owner.Id, AgentProposalSource.CurrentUser), Pick(await Send(new GetAgentProposal(partner), userId: ownerUser)));
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A16")]
    public async Task The_main_agent_on_the_terms_writes_the_portfolio_and_reassigning_keeps_the_history()
    {
        var group = await GroupId("DISTRIB");
        var first = await Send(Agent(Unique("A"), await Database.CreateUser("Primul", "AGENT_VANZARI")));
        var second = await Send(Agent(Unique("A"), await Database.CreateUser("Al doilea", "AGENT_VANZARI")));
        var partner = await Database.CreatePartner("Client portofoliu SRL");
        await Send(Terms(partner, group) with { SalesAgentId = first.Id });
        var rows = await Send(new GetAgentPortfolio(PartnerId: partner));
        Assert.Equal((first.Id, true, Today, (DateOnly?)null), (rows.Single().AgentId, rows.Single().IsPrimary, rows.Single().ValidFrom, rows.Single().ValidTo));

        // Mutarea de maine: randul de azi se inchide azi, noul agent incepe maine; conditiile clientului urmeaza randul valabil azi.
        var moved = await Send(new ReassignAgentPortfolio(first.Id, second.Id, Today.AddDays(1)));
        Assert.Equal(1, moved);
        rows = await Send(new GetAgentPortfolio(PartnerId: partner));
        Assert.Equal(2, rows.Count);
        Assert.Equal(Today, rows.Single(r => r.AgentId == first.Id).ValidTo);
        Assert.Equal(Today.AddDays(1), rows.Single(r => r.AgentId == second.Id).ValidFrom);
        Assert.Equal(first.Id, (await Send(new GetCustomerTerms(partner))).SalesAgentId);
        Assert.Equal(second.Id, (await Send(new GetAgentProposal(partner, OnDate: Today.AddDays(1)))).AgentId);
    }

    [Fact]
    [Trait("Criteriu", "02.03-V1-A12")]
    public async Task The_customer_catalog_refuses_duplicates_and_foreign_units_and_learning_makes_the_next_match_certain()
    {
        var partner = await Database.CreatePartner("Mega Retail Catalog SRL");
        var (variant, buc, bax, outside) = await NewVariant();
        var other = (await NewVariant()).VariantId;

        await Send(Item(partner, variant, "100234", bax));
        var duplicate = await Assert.ThrowsAsync<ErpException>(() => Send(Item(partner, other, "100 234", bax)));
        Assert.Equal("SALES_CUSTOMER_ITEM_DUPLICATE", duplicate.Code);
        var foreignUom = await Assert.ThrowsAsync<ErpException>(() => Send(Item(partner, variant, "100235", outside)));
        Assert.Equal("SALES_UOM_NOT_IN_ITEM_SET", foreignUom.Code);
        var supplier = await Assert.ThrowsAsync<ErpException>(() => Send(Item(Database.SupplierId, variant, "1", buc)));
        Assert.Equal("SALES_PARTNER_NOT_CUSTOMER", supplier.Code);

        var uneceBax = await Query<string>("SELECT UneceCode FROM core.UnitOfMeasure WHERE Id = @Id", new { Id = bax });
        var line = new CustomerIncomingLine(null, null, null, "Ceai verde LIPTON 0,5L la bax", uneceBax, 5m, null);
        Assert.Equal(CustomerMatchConfidence.None, (await Send(new MatchCustomerLines(partner, [line]))).Single().Confidence);

        var learned = await Send(new LearnCustomerItem(partner, null, line.Name, other, bax));
        Assert.True(learned.Changed);
        Assert.False((await Send(new LearnCustomerItem(partner, null, line.Name, other, bax))).Changed);

        var matches = await Send(new MatchCustomerLines(partner, [line, new CustomerIncomingLine(null, null, "100234", null, uneceBax, 1m, null)]));
        Assert.Equal((other, CustomerMatchStep.CatalogName), (matches[0].ItemVariantId!.Value, matches[0].Step!.Value));
        Assert.Equal((variant, CustomerMatchStep.CustomerCodeAndUom), (matches[1].ItemVariantId!.Value, matches[1].Step!.Value));
        var items = await Send(new GetCustomerItems(PartnerId: partner));
        Assert.Equal(CustomerItemSource.Learned, items.Single(i => i.ItemVariantId == other).Source);
    }

    [Fact]
    [Trait("Criteriu", "02.02-F3-8")]
    public async Task The_finance_balances_of_a_field_agent_are_limited_to_the_customers_of_the_portfolio()
    {
        var agentUser = await Database.CreateUser("Agent solduri", "AGENT_VANZARI");
        var agent = await Send(Agent(Unique("A"), agentUser));
        var (mine, other) = (await Database.CreatePartner("Client portofoliu SRL"), await Database.CreatePartner("Client străin SRL"));
        await Send(Portfolio(agent.Id, partnerId: mine));

        var visible = await InScope<Erp.Finance.Contracts.Settlement.IPartnerVisibility, IReadOnlyCollection<int>?>(v =>
            v.VisibleCustomersAsync(Database.CompanyId, agentUser, Today, Ct));
        Assert.NotNull(visible);
        Assert.Contains(mine, visible);
        Assert.DoesNotContain(other, visible);

        // Seful de vanzari (toti clientii) nu e restrictionat; rolul livrat al agentului vede soldurile (F3 8).
        Assert.Null(await InScope<Erp.Finance.Contracts.Settlement.IPartnerVisibility, IReadOnlyCollection<int>?>(v =>
            v.VisibleCustomersAsync(Database.CompanyId, Database.ChiefUserId, Today, Ct)));
        Assert.Equal(1, await Query<int>("""
            SELECT COUNT(*) FROM core.RolePermission AS rp JOIN core.Role AS r ON r.Id = rp.RoleId JOIN core.Permission AS p ON p.Id = rp.PermissionId
            WHERE r.Code = N'AGENT_VANZARI' AND p.Code = N'Fin.PartnerBalance.View'
            """));
    }

    private static SaveSalesAgent Agent(string code, int userId) =>
        new(null, code, "Agent " + code, userId, null, null, AgentKind.Field, null, null, 10m, null, new DateOnly(2026, 1, 1), null, true, null);

    private static SaveAgentPortfolio Portfolio(int agentId, int? partnerId = null, int? zoneId = null, int? customerGroupId = null) =>
        new(null, agentId, partnerId, zoneId, customerGroupId, true, null, null, null, new DateOnly(2026, 1, 1), null, null);

    private static SaveDeliveryPoint Point(int partnerId, int addressId, string code, bool isDefault) =>
        new(null, partnerId, addressId, code, null, "L–V 06:00–10:00", null, null, null, "Descărcare pe rampa 2", isDefault, true, null);

    private static SaveCustomerItem Item(int partnerId, int variantId, string code, int uomId) =>
        new(null, true, partnerId, variantId, code, null, uomId, null, true, null, null, true, null);

    private static (int, AgentProposalSource) Pick(AgentProposal p) => (p.AgentId!.Value, p.Source);

    private async Task<T> InScope<TService, T>(Func<TService, Task<T>> work)
        where TService : notnull
    {
        T result = default!;
        await InTransaction(async services => result = await work(Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<TService>(services)));
        return result;
    }

    private Task<int> NewAddress(int partnerId, string type, string? gln) => Query<int>("""
        INSERT INTO core.PartnerAddress (PartnerId, AddressType, Name, Address, City, CountyCode, CountryCode, Gln, CreatedBy)
        SELECT @PartnerId, Id, N'Punct ' + @Type, N'Str. Fabricii 1', N'Cluj-Napoca', N'CJ', 'RO', @Gln, 1 FROM core.AddressType WHERE Code = @Type;
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { PartnerId = partnerId, Type = type, Gln = gln });

    private Task<int> NewUserWithoutAccess() => Query<int>("""
        INSERT INTO core.[User] (SubjectId, UserName, DisplayName, IsActive, IsSystem, IsEmployee, CreatedBy)
        VALUES (NEWID(), @Name, @Name, 1, 1, 0, 1);
        SELECT CAST(SCOPE_IDENTITY() AS int);
        """, new { Name = Unique("fara.acces.").ToLowerInvariant() });

    private async Task<(int VariantId, int Buc, int Bax, int Outside)> NewVariant()
    {
        var code = Unique("V");
        var item = await Query<(int ItemId, int Base, int Box, int Outside)>("""
            DECLARE @Base int, @Set int;
            SELECT TOP (1) @Set = l.UomSetId, @Base = l.UomId FROM core.UomSetLine AS l WHERE l.IsBase = 1 ORDER BY l.UomSetId;
            DECLARE @Box int = (SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE Id <> @Base AND IsActive = 1
                                  AND Id NOT IN (SELECT UomId FROM core.UomSetLine WHERE UomSetId = @Set) ORDER BY Id);
            DECLARE @Outside int = (SELECT TOP (1) Id FROM core.UnitOfMeasure WHERE Id NOT IN (@Base, @Box) AND IsActive = 1
                                  AND Id NOT IN (SELECT UomId FROM core.UomSetLine WHERE UomSetId = @Set) ORDER BY Id DESC);
            INSERT INTO core.Item (Code, Name, ItemType, UomSetId, BaseUomId, DefaultVatRateId, IsStockable, CreatedBy)
            VALUES (@Code, N'Articol ' + @Code, 1, @Set, @Base, (SELECT TOP (1) Id FROM core.VatRate WHERE [Percent] > 0 ORDER BY Id), 1, 1);
            DECLARE @ItemId int = SCOPE_IDENTITY();
            INSERT INTO core.ItemUom (ItemId, UomId, FactorToBase) VALUES (@ItemId, @Base, 1), (@ItemId, @Box, 12);
            SELECT @ItemId AS ItemId, @Base AS [Base], @Box AS Box, @Outside AS Outside;
            """, new { Code = code });
        var variant = await Query<int>("""
            INSERT INTO core.ItemVariant (ItemId, Code, Name, CreatedBy) VALUES (@ItemId, @Code, @Code, 1);
            SELECT CAST(SCOPE_IDENTITY() AS int);
            """, new { item.ItemId, Code = code });
        return (variant, item.Base, item.Box, item.Outside);
    }
}
