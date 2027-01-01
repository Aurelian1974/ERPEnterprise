using System.Globalization;
using System.Text;
using Erp.Core.Contracts;
using Erp.Purchasing.Application;
using Erp.Purchasing.Application.Catalog;
using Erp.Purchasing.Application.Invoices;
using Erp.Purchasing.Application.Suppliers;
using Erp.Purchasing.Contracts;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Purchasing.Tests.Sql;

/// <summary>
/// Potrivirea liniilor din inbox-ul e-Factura, din ecran (02.04 A1 4.3, A5 4.1; R312): mai multe linii odată, ținerea minte după denumire sau tipar, centrul de cost al regulii,
/// corectarea pe loc, articolul implicit al furnizorului, propunerea din catalogul altui furnizor și factura de cheltuială „Gata” fără sursă.
/// </summary>
[Trait("Category", "Integration")]
[Trait("Criteriu", "02.04-A1-4.3")]
public sealed class EInvoiceMatchingIntegrationTests : InvoiceAccountingTestBase, IClassFixture<PurchasingDatabase>
{
    public EInvoiceMatchingIntegrationTests(PurchasingDatabase database) : base(database) =>
        Permissions.UnionWith([PurchasingPermissions.InboxView, PurchasingPermissions.InboxProcess, PurchasingPermissions.SupplierItemManage,
            PurchasingPermissions.SupplierTermsView, PurchasingPermissions.SupplierTermsManage]);

    private sealed record Sender(int Id, string Fiscal);

    private async Task<Sender> NewSender()
    {
        var supplier = await NewSupplier();
        var fiscal = Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        await Execute("UPDATE core.Partner SET FiscalCode = @fiscal WHERE Id = @supplier", new { fiscal, supplier });
        return new Sender(supplier, fiscal);
    }

    private static EInvoiceXmlLine Named(string name, decimal price = 100m, string? code = null, string unit = "H87") => new(code, name, 1m, price, 21m) { Unit = unit };

    private async Task<InboxItemDetail> Import(Sender s, string typeCode, params EInvoiceXmlLine[] lines)
    {
        var xml = EInvoiceXml.Invoice(Unique("PL "), s.Fiscal, Today, lines, typeCode: typeCode);
        var imported = await Send(new ImportEInvoices("factura.xml", Convert.ToBase64String(Encoding.UTF8.GetBytes(xml))));
        return await Send(new GetInboxItem(Assert.Single(imported.Created)));
    }

    private async Task<int> Project()
    {
        var project = await CostCenter();
        await Execute("UPDATE core.DimensionValue SET DimensionType = 'PROJECT' WHERE Id = @project", new { project });
        return project;
    }

    private Task<InboxItemDetail> Import(Sender s, params EInvoiceXmlLine[] lines) => Import(s, "380", lines);

    /// <summary>Potrivirea tuturor liniilor elementului cu articolul dat, ținută minte dacă nu se cere altfel.</summary>
    private static MatchInboxLines Match(InboxItemDetail item, int variant, int? uom = null, bool remember = true, string? pattern = null, int? costCenter = null) =>
        new(item.Header.Id, [.. item.Lines.Select(l => l.Id)], variant, uom, remember, pattern, costCenter);

    private async Task<SupplierInvoiceDetail> Registered(InboxItemDetail item) => await Send(new GetSupplierInvoice((await Send(new RegisterInboxItem(item.Header.Id))).Id));

    private Task<int> CatalogRows(Sender s, bool active = true) =>
        Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @Id AND IsActive = @active", new { s.Id, active });

    private static (int?, MatchStep?, MatchConfidence) Found(InboxLineDto line) => (line.ItemVariantId, (MatchStep?)line.MatchStep, (MatchConfidence)line.Confidence);

    private static async Task<ErpException> Refused(Func<Task> action) => await Assert.ThrowsAnyAsync<ErpException>(action);

    private Task AutoDraft(bool on) => Execute("UPDATE purch.PurchaseSettings SET EInvoiceAutoDraft = @on WHERE CompanyId = @CompanyId", new { on, Database.CompanyId });

    [Fact]
    public async Task Several_lines_are_matched_at_once_with_one_generic_item_and_the_next_invoice_is_ready_by_itself()
    {
        var sender = await NewSender();
        var (pastry, unit) = await ServiceItem();
        var unitCode = await Query<string>("SELECT Code FROM core.UnitOfMeasure WHERE Id = @unit", new { unit });
        EInvoiceXmlLine[] lines = [Named("Croissant cu unt 80 g", 40m), Named("Plăcintă cu brânză", 60m), Named("Covrig cu susan", 25m)];

        var item = await Import(sender, lines);
        Assert.Equal((InboxStatus.PartiallyMatched, true), (item.Header.Status, item.RememberMatches));
        // Numai două linii: elementul mai așteaptă linia a treia.
        var partial = await Send(Match(item, pastry) with { LineIds = [item.Lines[0].Id, item.Lines[1].Id] });
        Assert.Equal(InboxStatus.PartiallyMatched, partial.Header.Status);
        Assert.Null(partial.Lines[2].ItemVariantId);
        var ready = await Send(Match(item, pastry) with { LineIds = [item.Lines[2].Id] });
        Assert.Equal(InboxStatus.Ready, ready.Header.Status);
        Assert.All(ready.Lines, l => Assert.Equal((pastry, null, MatchConfidence.Certain), Found(l)));
        Assert.All(ready.Lines, l => Assert.Equal(unitCode, l.UomCode));

        var invoice = await Registered(ready);
        Assert.Equal(lines.Select(l => (pastry, l.Name, l.Net)), invoice.Lines.Select(l => (l.ItemVariantId, l.Notes!, l.NetAmount)));
        Assert.Equal(3, await CatalogRows(sender));

        var next = await Import(sender, lines[1], lines[0]);
        Assert.Equal(InboxStatus.Ready, next.Header.Status);
        Assert.All(next.Lines, l => Assert.Equal((pastry, MatchStep.CatalogName, MatchConfidence.Certain), Found(l)));
    }

    [Fact]
    public async Task A_match_that_is_not_remembered_writes_nothing_in_the_catalog()
    {
        var sender = await NewSender();
        var (item, _) = await ServiceItem();
        Assert.Equal(InboxStatus.Ready, (await Send(Match(await Import(sender, Named("Pixuri albastre")), item, remember: false))).Header.Status);
        Assert.Equal(0, await CatalogRows(sender) + await CatalogRows(sender, active: false));
        Assert.Empty(await Send(new GetMatchRules(sender.Id)));
        Assert.Null((await Import(sender, Named("Pixuri albastre"))).Lines.Single().ItemVariantId);
        // Bifa „ține minte” vine propusă după setarea firmei.
        await Execute("UPDATE purch.PurchaseSettings SET EInvoiceAutoLearn = 0 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        try
        {
            Assert.False((await Import(sender, Named("Pixuri albastre"))).RememberMatches);
        }
        finally
        {
            await Execute("UPDATE purch.PurchaseSettings SET EInvoiceAutoLearn = 1 WHERE CompanyId = @CompanyId", new { Database.CompanyId });
        }

        // Linia altui element și linia inexistentă nu se potrivesc; centrul de cost și tiparul cer ținerea minte.
        var (first, second) = (await Import(sender, Named("A")), await Import(sender, Named("B")));
        Assert.Equal(ErpErrorKind.NotFound, (await Refused(() => Send(Match(first, item) with { LineIds = [first.Lines[0].Id, second.Lines[0].Id] }))).Kind);
        foreach (var wrong in new[] { Match(first, item) with { LineIds = [] }, Match(first, item, remember: false, pattern: "A*"), Match(first, item, pattern: " * "),
            Match(first, item, costCenter: 1), Match(first, item) with { ProjectId = 1 } })
        {
            Assert.Equal(CoreErrorCodes.Validation, (await Refused(() => Send(wrong))).Code);
        }
    }

    [Fact]
    public async Task A_name_pattern_becomes_a_rule_and_its_cost_center_reaches_the_automatic_draft()
    {
        var sender = await NewSender();
        var (rent, uom) = await ServiceItem();
        var (costCenter, project) = (await CostCenter(), await Project());
        // Unitatea „lună” nu e în setul articolului: articolul nestocabil o ia pe a lui.
        var december = await Import(sender, Named("Chirie decembrie 2026", 1000m, unit: "MON"));

        Permissions.Remove(PurchasingPermissions.SupplierItemManage);
        Assert.Equal(ErpErrorKind.Forbidden, (await Refused(() => Send(Match(december, rent, pattern: "Chirie*")))).Kind);
        Permissions.Add(PurchasingPermissions.SupplierItemManage);
        var missed = Assert.IsType<ErpValidationException>(await Refused(() => Send(Match(december, rent, pattern: "Energie*"))));
        Assert.Contains("Chirie decembrie 2026", Assert.Single(missed.Errors["pattern"]));
        // Centrul de cost inexistent, al altei firme sau de alt fel (un proiect) nu trece pe linie.
        var foreign = await CostCenter();
        await Execute("UPDATE core.DimensionValue SET CompanyId = @OtherCompanyId WHERE Id = @foreign", new { foreign, Database.OtherCompanyId });
        foreach (var wrong in new[] { int.MaxValue, foreign, project })
        {
            // Refuzul e al scrierii liniei („al liniei”), dinaintea regulii, care are verificarea ei.
            var refused = await Refused(() => Send(Match(december, rent, pattern: "Chirie*", costCenter: wrong)));
            Assert.Equal("PURCH_INVALID_REFERENCE", refused.Code);
            Assert.Contains("proiectul liniei", refused.Message);
        }

        var matched = await Send(Match(december, rent, pattern: "Chirie*", costCenter: costCenter) with { ProjectId = project });
        Assert.Equal((InboxStatus.Ready, costCenter, project, uom),
            (matched.Header.Status, matched.Lines.Single().CostCenterId!.Value, matched.Lines.Single().ProjectId!.Value, matched.Lines.Single().UomId!.Value));
        var rule = Assert.Single(await Send(new GetMatchRules(sender.Id)));
        Assert.Equal(("Chirie*", rent, costCenter, project, SaveMatchRule.DefaultPriority),
            (rule.Pattern, rule.ItemVariantId, rule.CostCenterId!.Value, rule.ProjectId!.Value, rule.Priority));
        Assert.Equal((rule.CostCenterCode, rule.ProjectCode), (matched.Lines.Single().CostCenterCode, matched.Lines.Single().ProjectCode));
        Assert.Equal(0, await CatalogRows(sender));
        // Confirmarea fără tipar a unei linii prinse de regulă îi lasă centrul de cost și proiectul.
        var confirmed = (await Send(Match(matched, rent, remember: false))).Lines.Single();
        Assert.Equal((costCenter, project), (confirmed.CostCenterId!.Value, confirmed.ProjectId!.Value));

        await AutoDraft(true);
        try
        {
            var january = await Import(sender, Named("CHIRIE ianuarie 2027", 1000m, unit: "MON"));
            Assert.Equal(InboxStatus.Registered, january.Header.Status);
            Assert.Equal((rent, MatchStep.NameRule, MatchConfidence.Certain), Found(january.Lines.Single()));
            var line = (await Send(new GetSupplierInvoice(january.Header.InvoiceId!.Value))).Lines.Single();
            Assert.Equal((rent, uom, costCenter, project, 1000m), (line.ItemVariantId, line.UomId, line.CostCenterId!.Value, line.ProjectId!.Value, line.NetAmount));
        }
        finally
        {
            await AutoDraft(false);
        }

        // Același tipar, scris altfel, mută regula pe articolul nou, nu face încă una.
        var (parking, _) = await ServiceItem();
        await Send(Match(await Import(sender, Named("Chirie parcare")), parking, pattern: " chirie* "));
        var moved = Assert.Single(await Send(new GetMatchRules(sender.Id)));
        Assert.Equal((rule.Id, parking, (int?)null), (moved.Id, moved.ItemVariantId, moved.CostCenterId));
    }

    /// <summary>Linia luată din NIR ține centrul de cost și proiectul ei; ce îi lipsește vine de la regula care a potrivit linia.</summary>
    [Fact]
    public async Task A_line_with_a_source_keeps_its_own_cost_center_and_takes_the_missing_ones_from_the_rule()
    {
        var sender = await NewSender();
        var warehouse = await NewWarehouse();
        var (own, ofRule, project) = (await CostCenter(), await CostCenter(), await Project());
        foreach (var (name, costCenter) in new[] { ("Cărămidă", (int?)own), ("Ciment", null) })
        {
            var (goods, uom) = await NewStockItem();
            await Send(new SaveMatchRule(null, sender.Id, $"{name}*", goods, 100, ofRule, project, true, null));
            var receipt = await ReceiptFrom(await SentOrder(sender.Id, warehouse, OrderLine(goods, uom, 1m, 100m)), 1m);
            await Execute("UPDATE purch.GoodsReceiptLine SET CostCenterId = @costCenter WHERE Id = @Id", new { costCenter, receipt.Lines[0].Id });
        }

        var item = await Import(sender, Named("Cărămidă plină"), Named("Ciment alb"));
        Assert.Equal(InboxStatus.Ready, item.Header.Status);
        Assert.All(item.Lines, l => Assert.Equal((true, ofRule, project), (l.SourceLineId is not null, l.CostCenterId!.Value, l.ProjectId!.Value)));
        Assert.Equal([(own, project), (ofRule, project)], (await Registered(item)).Lines.Select(l => (l.CostCenterId!.Value, l.ProjectId!.Value)));
    }

    /// <summary>Cât un utilizator potrivește o linie, altul reia potrivirea elementului: reluarea așteaptă și nu scrie înapoi linia așa cum era înainte.</summary>
    [Fact]
    public async Task A_refresh_running_beside_a_match_keeps_the_line_matched_meanwhile()
    {
        var sender = await NewSender();
        var ((first, uom), (second, _)) = (await ServiceItem(), await ServiceItem());
        var item = await Import(sender, Named("Curățenie"), Named("Pază"));

        var refreshed = await WhileOpen("""
            EXEC purch.usp_EInvoiceInbox_SaveMatch @CompanyId = @CompanyId, @Id = @Id, @PartnerId = @Partner, @Status = 2, @Lines = @Lines, @ActorId = 1;
            """, new
        {
            Database.CompanyId, item.Header.Id, Partner = sender.Id, Lines = $$"""[{"LineId":{{item.Lines[0].Id}},"ItemVariantId":{{first}},"UomId":{{uom}},"Confidence":2}]""",
        }, () => Send(new RefreshInboxItem(item.Header.Id)));
        Assert.Equal([first, null], (await refreshed).Lines.Select(l => l.ItemVariantId));
        Assert.Equal([first, second], (await Send(Match(item, second, remember: false) with { LineIds = [item.Lines[1].Id] })).Lines.Select(l => l.ItemVariantId!.Value));
    }

    /// <summary>Înregistrarea pornită în timpul unei corectări o așteaptă: factura iese cu articolul corectat, nu cu cel de dinainte.</summary>
    [Fact]
    public async Task A_registration_running_beside_a_correction_takes_the_corrected_item()
    {
        var sender = await NewSender();
        var ((wrong, _), (right, uom)) = (await ServiceItem(), await ServiceItem());
        var item = await Send(Match(await Import(sender, Named("Curierat")), wrong, remember: false));
        Assert.Equal(InboxStatus.Ready, item.Header.Status);

        var registered = await WhileOpen("""
            EXEC purch.usp_EInvoiceInbox_SaveMatch @CompanyId = @CompanyId, @Id = @Id, @PartnerId = @Partner, @Status = @Ready, @Lines = @Lines, @ActorId = 1;
            """, new
        {
            Database.CompanyId, item.Header.Id, Partner = sender.Id, Ready = (byte)InboxStatus.Ready,
            Lines = $$"""[{"LineId":{{item.Lines[0].Id}},"ItemVariantId":{{right}},"UomId":{{uom}},"Confidence":2}]""",
        }, () => Send(new RegisterInboxItem(item.Header.Id)));
        Assert.Equal(right, (await Send(new GetSupplierInvoice((await registered).Id))).Lines.Single().ItemVariantId);
    }

    /// <summary>Rulează <paramref name="sql"/> într-o tranzacție deschisă, pornește <paramref name="other"/>, verifică că așteaptă după ea și abia apoi o confirmă.</summary>
    private async Task<Task<T>> WhileOpen<T>(string sql, object parameters, Func<Task<T>> other)
    {
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await connection.ExecuteAsync(sql, parameters, transaction);
        var waiting = Task.Run(other, Ct);
        for (var turn = 0; turn < 600 && !waiting.IsCompleted
            && await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID", transaction: transaction) == 0; turn++)
        {
            await Task.Delay(50, Ct);
        }

        Assert.False(waiting.IsCompleted, "a doua operație nu a așteptat-o pe prima");
        await transaction.CommitAsync(Ct);
        return waiting;
    }

    [Fact]
    public async Task The_same_pattern_is_active_once_for_a_supplier_even_when_two_users_write_it_together()
    {
        var sender = await NewSender();
        var ((first, _), (second, _)) = (await ServiceItem(), await ServiceItem());
        var item = await Import(sender, Named("Salubritate decembrie"));
        var together = await WhileOpen("""
            EXEC purch.usp_SupplierItemMatchRule_Save @CompanyId = @CompanyId, @PartnerId = @Id, @Pattern = N'Salubritate*', @PatternSearch = N'salubritate*', @ItemVariantId = @first,
                 @Priority = 100, @IsActive = 1, @ActorId = 1;
            """, new { Database.CompanyId, sender.Id, first }, () => Send(Match(item, second, pattern: "SALUBRITATE*")));
        Assert.Equal("PURCH_MATCH_RULE_DUPLICATE", (await Refused(() => together)).Code);
        var rule = Assert.Single(await Send(new GetMatchRules(sender.Id)));
        Assert.Equal(first, rule.ItemVariantId);
        Assert.Null((await Send(new GetInboxItem(item.Header.Id))).Lines.Single().ItemVariantId);

        // Din catalog la fel, și la reactivare; a doua oară din inbox mută regula, nu o dublează.
        var copy = new SaveMatchRule(null, sender.Id, " salubritate* ", second, 5, null, null, true, null);
        Assert.Equal("PURCH_MATCH_RULE_DUPLICATE", (await Refused(() => Send(copy))).Code);
        var inactive = await Send(copy with { IsActive = false });
        Assert.Equal("PURCH_MATCH_RULE_DUPLICATE", (await Refused(() => Send(copy with { Id = inactive.Id, RowVersion = inactive.RowVersion }))).Code);
        await Send(Match(item, second, pattern: "Salubritate*"));
        Assert.Equal([(inactive.Id, second, false), (rule.Id, second, true)],
            (await Send(new GetMatchRules(sender.Id))).Select(r => (r.Id, r.ItemVariantId, r.IsActive)).OrderBy(r => r.IsActive));
    }

    [Fact]
    public async Task The_cost_targets_of_a_rule_are_the_ones_valid_today_in_the_company()
    {
        var current = await CostCenter();
        var (inactive, expired, foreign, project) = (await CostCenter(), await CostCenter(), await CostCenter(), await CostCenter());
        await Execute("""
            UPDATE core.DimensionValue SET IsActive = 0 WHERE Id = @inactive;
            UPDATE core.DimensionValue SET ValidFrom = '2020-01-01', ValidTo = DATEADD(DAY, -1, @Today) WHERE Id = @expired;
            UPDATE core.DimensionValue SET CompanyId = @OtherCompanyId WHERE Id = @foreign;
            UPDATE core.DimensionValue SET DimensionType = 'PROJECT', ValidFrom = @Today, ValidTo = @Today WHERE Id = @project;
            """, new { inactive, expired, foreign, project, Today, Database.OtherCompanyId });

        var targets = (await Send(new GetCostTargets())).ToDictionary(t => t.Id, t => t.DimensionType);
        Assert.Equal(("COST_CENTER", "PROJECT"), (targets[current], targets[project]));
        Assert.DoesNotContain(targets.Keys, id => id == inactive || id == expired || id == foreign);
    }

    [Theory]
    [InlineData("COD-1")]
    [InlineData(null)]
    public async Task A_wrong_match_is_corrected_in_place_and_the_learned_row_moves_to_the_new_item(string? code)
    {
        var sender = await NewSender();
        var ((wrong, _), (right, _)) = (await ServiceItem(), await ServiceItem());
        await Send(Match(await Import(sender, Named("Abonament service", code: code)), wrong));
        var item = await Import(sender, Named("Abonament service", code: code));
        Assert.Equal((wrong, MatchConfidence.Certain), (item.Lines.Single().ItemVariantId!.Value, (MatchConfidence)item.Lines.Single().Confidence));

        Assert.Equal(right, (await Send(Match(item, right))).Lines.Single().ItemVariantId);
        Assert.Equal((1, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
        Assert.Equal(right, (await Import(sender, Named("Abonament service", code: code))).Lines.Single().ItemVariantId);

        // Un tipar pus peste codul învățat trece înaintea rândului: altfel codul ar câștiga și centrul de cost al regulii s-ar pierde.
        var costCenter = await CostCenter();
        await Send(Match(await Import(sender, Named("Abonament service", code: code)), right, pattern: "Abonament*", costCenter: costCenter));
        var next = (await Import(sender, Named("Abonament service", code: code))).Lines.Single();
        Assert.Equal((right, MatchStep.NameRule, costCenter), (next.ItemVariantId!.Value, (MatchStep)next.MatchStep!.Value, next.CostCenterId!.Value));
        // Regula e a firmei ei: rândul învățat rămâne și potrivește în continuare linia în celelalte firme.
        await InTransaction(async services =>
        {
            var there = await services.GetRequiredService<ISupplierCatalog>().MatchAsync(Database.OtherCompanyId, sender.Id,
                [new IncomingLine(code, null, null, "Abonament service", "H87", 1m, 100m, null)], Ct);
            Assert.Equal((right, code is null ? MatchStep.CatalogName : MatchStep.SupplierCodeAndUom, null), (there[0].ItemVariantId, there[0].Step, there[0].SuggestedCostCenterId));
        }, Database.OtherCompanyId);
    }

    /// <summary>Rândul învățat greșit e al tuturor firmelor: se corectează și când regula firmei curente prinde linia și îl ascunde aici.</summary>
    [Theory]
    [InlineData("COD-2")]
    [InlineData(null)]
    public async Task A_wrong_learned_row_hidden_by_a_rule_of_the_company_is_corrected_for_all_companies(string? code)
    {
        var sender = await NewSender();
        var ((wrong, _), (right, _)) = (await ServiceItem(), await ServiceItem());
        var line = Named("Abonament internet", code: code);
        await Send(Match(await Import(sender, line), wrong));
        await Send(new SaveMatchRule(null, sender.Id, "Abonament*", right, 100, null, null, true, null));

        await Send(Match(await Import(sender, line), right));
        Assert.Equal((1, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
        await InTransaction(async services =>
        {
            var there = await services.GetRequiredService<ISupplierCatalog>().MatchAsync(Database.OtherCompanyId, sender.Id,
                [new IncomingLine(code, null, null, line.Name, "H87", 1m, 100m, null)], Ct);
            Assert.Equal((right, MatchConfidence.Certain), (there[0].ItemVariantId, there[0].Confidence));
        }, Database.OtherCompanyId);
    }

    /// <summary>Rândul învățat pe un articol dezactivat între timp nu mai potrivește nimic, dar nici nu oprește ținerea minte a articolului care l-a înlocuit.</summary>
    [Theory]
    [InlineData("COD-4")]
    [InlineData(null)]
    public async Task A_learned_row_of_an_item_deactivated_meanwhile_gives_way_to_the_new_item(string? code)
    {
        var sender = await NewSender();
        var ((old, _), (current, _)) = (await ServiceItem(), await ServiceItem());
        var line = Named("Hosting", code: code);
        await Send(Match(await Import(sender, line), old));
        await Execute("UPDATE i SET IsActive = 0 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @old", new { old });

        await Send(Match(await Import(sender, line), current));
        Assert.Equal((1, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
        Assert.Equal((current, MatchConfidence.Certain), ((await Import(sender, line)).Lines.Single().ItemVariantId, (MatchConfidence)(await Import(sender, line)).Lines.Single().Confidence));
    }

    /// <summary>Două coduri ale furnizorului cu aceeași denumire sunt două produse: corectarea unuia nu îl strică pe celălalt.</summary>
    [Fact]
    public async Task Correcting_a_line_leaves_the_learned_row_of_another_code_with_the_same_name()
    {
        var sender = await NewSender();
        var ((black, _), (blue, _)) = (await ServiceItem(), await ServiceItem());
        await Send(Match(await Import(sender, Named("Cartuș", code: "N-1")), black));
        var second = await Import(sender, Named("Cartuș", code: "A-1"));
        Assert.Equal((black, MatchStep.CatalogName, MatchConfidence.Certain), Found(second.Lines.Single()));

        await Send(Match(second, blue));
        Assert.Equal([black, blue], (await Import(sender, Named("Cartuș", code: "N-1"), Named("Cartuș", code: "A-1"))).Lines.Select(l => l.ItemVariantId!.Value));
        Assert.Equal((2, 0), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>Linia fără cod, corectată, își schimbă numai rândul ei: codul cu aceeași denumire, învățat pe alt articol, rămâne al lui.</summary>
    [Fact]
    public async Task Correcting_a_line_without_code_leaves_the_learned_row_of_a_code_with_the_same_name()
    {
        var sender = await NewSender();
        var ((black, _), (blue, _)) = (await ServiceItem(), await ServiceItem());
        await Send(Match(await Import(sender, Named("Cartuș", code: "N-1")), black));
        var plain = await Import(sender, Named("Cartuș"));
        Assert.Equal((black, MatchStep.CatalogName, MatchConfidence.Certain), Found(plain.Lines.Single()));

        await Send(Match(plain, blue));
        Assert.Equal([black, blue], (await Import(sender, Named("Cartuș", code: "N-1"), Named("Cartuș"))).Lines.Select(l => l.ItemVariantId!.Value));
        Assert.Equal((2, 0), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>Același cod, la bucată (sau fără unitate) un articol și la cutie altul: fiecare unitate a furnizorului își ține articolul, și când una se corectează.</summary>
    [Theory]
    [InlineData("H87")]
    [InlineData("")]
    public async Task The_same_code_in_two_supplier_units_keeps_an_item_for_each(string unit)
    {
        var sender = await NewSender();
        var ((single, piece), (pack, packPiece)) = (await NewStockItem(), await NewStockItem());
        var box = await UnitOf(pack, packPiece, 12m);
        await Send(Match(await Import(sender, Named("Apă plată", code: "BX-1", unit: unit)), single, piece));
        // Codul are un singur rând, deci linia la cutie vine pe articolul lui, până o corectează omul.
        var boxed = await Import(sender, Named("Apă plată", code: "BX-1", unit: "XBX"));
        Assert.Equal((single, MatchStep.SupplierCode, MatchConfidence.Certain), Found(boxed.Lines.Single()));
        await Send(Match(boxed, pack, box));

        var next = await Import(sender, Named("Apă plată", code: "BX-1", unit: unit), Named("Apă plată", code: "BX-1", unit: "XBX"));
        Assert.Equal([(single, piece), (pack, box)], next.Lines.Select(l => (l.ItemVariantId!.Value, l.UomId!.Value)));
        Assert.Equal((2, 0), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>
    /// Fiecare linie rămâne la articolul și UM-ul ținute minte pentru ea, orice s-ar ține minte apoi pe același cod (fără cod: aceeași denumire): în aceeași unitate a furnizorului
    /// sau în alta, pe același articol sau pe altul, în același UM al nostru sau în altul, lângă un rând învățat sau unul scris de om. Ce nu se poate ține minte se refuză și nu
    /// schimbă nimic.
    /// </summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public async Task Each_line_keeps_what_was_remembered_for_it(bool coded, bool written)
    {
        var ((first, piece), (second, _)) = (await NewStockItem(), await NewStockItem());
        var (box, otherBox) = (await UnitOf(first, piece, 12m), await UnitOf(second, piece, 12m));
        // Denumirea se schimbă lunar la linia cu cod, deci numai codul și unitatea o recunosc.
        EInvoiceXmlLine Line(string unit, string month) => Named(coded ? $"Abonament {month}" : "Abonament", code: coded ? "AB-1" : null, unit: unit);

        // H87 are UM la noi; ANN nu are, iar linia fără unitate e și ea o linie aparte.
        foreach (var (unit, item, uom) in from unit in new[] { "H87", "ANN", "" } from to in new[] { (first, piece), (first, box), (second, piece), (second, otherBox) }
                 select (unit, to.Item1, to.Item2))
        {
            var sender = await NewSender();
            await Send(new SaveUomMap(null, sender.Id, "H87", null, piece, null));
            if (written)
            {
                await Send(new SaveSupplierItem(null, sender.Id, first, false, coded ? "AB-1" : null, coded ? null : "Abonament", null, piece, null, null, null, false, null, 1, true, null));
            }
            else
            {
                await Send(Match(await Import(sender, Line("H87", "decembrie")), first, piece));
            }

            var isSameRow = (item, uom) == (first, piece);
            var refusal = coded && (item, uom) == (second, piece) && (written || unit != "H87") ? "PURCH_SUPPLIER_ITEM_DUPLICATE"
                : written && unit == "H87" && !isSameRow ? InboxErrorCodes.MatchNotKept : null;
            var rows = await CatalogRows(sender);
            var correction = Match(await Import(sender, Line(unit, "ianuarie")), item, uom);
            if (refusal is null)
            {
                await Send(correction);
            }
            else
            {
                Assert.Equal((unit, item, uom, refusal), (unit, item, uom, (await Refused(() => Send(correction))).Code));
                Assert.Equal((rows, 0), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
            }

            var next = (await Import(sender, Line("H87", "februarie"), Line(unit, "februarie"))).Lines;
            var expected = unit == "H87" && refusal is null ? (item, uom) : (first, piece);
            Assert.Equal((unit, item, uom, expected, MatchConfidence.Certain),
                (unit, item, uom, (next[0].ItemVariantId!.Value, next[0].UomId!.Value), (MatchConfidence)next[0].Confidence));
            if (unit != "H87" && refusal is null)
            {
                Assert.Equal((unit, item, uom, MatchConfidence.Certain), (unit, next[1].ItemVariantId!.Value, next[1].UomId!.Value, (MatchConfidence)next[1].Confidence));
                Assert.Equal((isSameRow ? 1 : 2, 0), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
            }
        }
    }

    /// <summary>
    /// Două rânduri scrise de om pe același cod, în UM-uri diferite: linia rămâne pe cel din unitatea ei. Ținută minte pe celălalt, ar veni sigur numai cât denumirea lunii e cea
    /// ținută minte, deci se refuză de la început, cu motivul, și nu schimbă nimic.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_line_is_not_remembered_on_a_written_row_while_another_one_has_its_unit(bool sameItem)
    {
        var sender = await NewSender();
        var ((first, piece), (second, _)) = (await NewStockItem(), await NewStockItem());
        var item = sameItem ? first : second;
        var box = await UnitOf(item, piece, 12m);
        await Send(new SaveUomMap(null, sender.Id, "H87", null, piece, null));
        foreach (var (variant, uom) in new[] { (first, piece), (item, box) })
        {
            await Send(new SaveSupplierItem(null, sender.Id, variant, false, "AB-1", null, null, uom, null, null, null, false, null, 1, true, null));
        }

        var refused = await Refused(async () => await Send(Match(await Import(sender, Named("Abonament ianuarie", code: "AB-1")), item, box)));
        Assert.Equal(InboxErrorCodes.MatchNotKept, refused.Code);
        Assert.Contains(sameItem ? "Unități de măsură" : "alt articol", refused.Message, StringComparison.Ordinal);
        Assert.Equal((2, 0, 0), await Query<(int, int, int)>("""
            SELECT COUNT(*), COUNT(s.SupplierNameSearch), (SELECT COUNT(*) FROM purch.SupplierItemUnit AS u JOIN purch.SupplierItem AS x ON x.Id = u.SupplierItemId AND x.PartnerId = @Id)
            FROM purch.SupplierItem AS s WHERE s.PartnerId = @Id AND s.IsActive = 1
            """, new { sender.Id }));
        var next = (await Import(sender, Named("Abonament februarie", code: "AB-1"))).Lines.Single();
        Assert.Equal((first, piece, MatchConfidence.Certain), (next.ItemVariantId!.Value, next.UomId!.Value, (MatchConfidence)next.Confidence));
    }

    /// <summary>Potrivirea unei linii în altă firmă a grupului, fără să se scrie nimic.</summary>
    private async Task<(int?, int?, MatchConfidence)> There(Sender s, EInvoiceXmlLine line)
    {
        MatchResult? found = null;
        await InTransaction(async services => found = Assert.Single(await services.GetRequiredService<ISupplierCatalog>().MatchAsync(Database.OtherCompanyId, s.Id,
            [new IncomingLine(line.Code, null, null, line.Name, line.Unit, 1m, 100m, null)], Ct)), Database.OtherCompanyId);
        return (found!.ItemVariantId, found.UomId, found.Confidence);
    }

    /// <summary>
    /// Altă firmă are rândul ei la furnizor, scris numai pentru ea, pe codul liniei, pe alt cod sau numai pe denumirea ei: ce ține minte firma curentă rămâne al ei, în același UM
    /// sau în altul. Linia celeilalte firme vine în continuare pe articolul scris de omul ei, iar rândul i se poate salva.
    /// </summary>
    [Theory]
    [InlineData("AB-1", "AB-1", true, "Abonament")]
    [InlineData("AB-1", "AB-1", false, "Abonament")]
    [InlineData(null, null, true, "Abonament")]
    [InlineData(null, "AB-1", false, "Abonament")]
    [InlineData("AB-1", null, true, "Abonament")]
    [InlineData("AB-1", null, false, "Abonament sediu")]
    [InlineData("AB-1", "ZZ-9", false, "Abonament")]
    public async Task A_line_remembered_here_does_not_change_the_one_of_a_company_with_its_own_rows(string? code, string? codeThere, bool sameUom, string name)
    {
        var sender = await NewSender();
        var ((theirs, piece), (ours, _)) = (await NewStockItem(), await NewStockItem());
        var uom = sameUom ? piece : await UnitOf(ours, piece, 12m);
        var (line, lineThere) = (Named(name, code: code, unit: "ANN"), Named("Abonament", code: code, unit: "ANN"));
        var written = new SaveSupplierItem(null, sender.Id, theirs, false, codeThere, "Abonament", null, piece, null, null, null, false, null, 1, true, null);
        var saved = await Send(written, companyId: Database.OtherCompanyId);
        Assert.Equal((theirs, piece, MatchConfidence.Certain), await There(sender, lineThere));

        await Send(Match(await Import(sender, line), ours, uom));

        var next = (await Import(sender, line)).Lines.Single();
        Assert.Equal((ours, uom, MatchConfidence.Certain), (next.ItemVariantId!.Value, next.UomId!.Value, (MatchConfidence)next.Confidence));
        Assert.Equal((theirs, piece, MatchConfidence.Certain), await There(sender, lineThere));
        Assert.Equal(Database.CompanyId, await Query<int?>("SELECT CompanyId FROM purch.SupplierItem WHERE PartnerId = @Id AND Source = 3", new { sender.Id }));
        await Send(written with { Id = saved.Id, MinOrderQty = 5m, RowVersion = saved.RowVersion }, companyId: Database.OtherCompanyId);
        // Corectată aici, linia rămâne tot numai a firmei curente.
        await Send(Match(await Import(sender, line), theirs, piece));
        Assert.Equal(theirs, (await Import(sender, line)).Lines.Single().ItemVariantId);
        Assert.Equal((2, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>Rândul pe care altă firmă tocmai îl salvează se vede: învățarea îl așteaptă și rămâne a firmei curente.</summary>
    [Fact]
    public async Task A_row_another_company_is_saving_meanwhile_keeps_its_line()
    {
        var sender = await NewSender();
        var ((theirs, piece), (ours, _)) = (await NewStockItem(), await NewStockItem());
        var line = Named("Abonament", code: "AB-1", unit: "ANN");
        var item = await Import(sender, line);
        var remembered = await WhileOpen("""
            DECLARE @Saved TABLE (Id int, RowVersion binary(8));
            INSERT INTO @Saved
            EXEC purch.usp_SupplierItem_Save @CompanyId = @OtherCompanyId, @AllCompanies = 0, @PartnerId = @Id, @ItemVariantId = @theirs, @SupplierCode = N'AB-1',
                @PurchaseUomId = @piece, @IsPreferred = 0, @Source = 1, @IsActive = 1, @ActorId = 1;
            """, new { Database.OtherCompanyId, sender.Id, theirs, piece }, () => Send(Match(item, ours, piece)));
        await remembered;
        Assert.Equal(ours, (await Import(sender, line)).Lines.Single().ItemVariantId);
        Assert.Equal((theirs, piece, MatchConfidence.Certain), await There(sender, line));
    }

    /// <summary>
    /// Codul are deja rândul general în UM-ul ales, iar linia altei firme vine sigur, după denumire, pe rândul ei cu același cod: ținută minte aici, linia primește rândul firmei
    /// curente, nu unitatea pe rândul general, care ar muta-o și acolo.
    /// </summary>
    [Fact]
    public async Task Remembering_the_article_of_a_general_row_does_not_give_it_the_line_of_another_company()
    {
        var sender = await NewSender();
        var ((ours, piece), (theirs, _)) = (await NewStockItem(), await NewStockItem());
        var box = await UnitOf(theirs, piece, 12m);
        var line = Named("Abonament", code: "AB-1", unit: "ANN");
        SaveSupplierItem Written(int item, int uom, string name, bool all) => new(null, sender.Id, item, all, "AB-1", name, null, uom, null, null, null, false, null, 1, true, null);
        await Send(Written(ours, piece, "Altceva", all: true));
        await Send(Written(theirs, box, "Abonament", all: false), companyId: Database.OtherCompanyId);
        Assert.Equal((theirs, box, MatchConfidence.Certain), await There(sender, line));

        await Send(Match(await Import(sender, line), ours, piece));

        Assert.Equal(ours, (await Import(sender, line)).Lines.Single().ItemVariantId);
        Assert.Equal((theirs, box, MatchConfidence.Certain), await There(sender, line));
        Assert.Equal([null, Database.CompanyId, Database.OtherCompanyId], (await QueryList<int?>("SELECT CompanyId FROM purch.SupplierItem WHERE PartnerId = @Id", new { sender.Id })).Order());
        Assert.Equal([Database.CompanyId], await QueryList<int?>("""
            SELECT s.CompanyId FROM purch.SupplierItemUnit AS u JOIN purch.SupplierItem AS s ON s.Id = u.SupplierItemId WHERE s.PartnerId = @Id
            """, new { sender.Id }));
    }

    /// <summary>
    /// Când altă firmă are rânduri numai ale ei la furnizor, corectarea făcută aici rămâne a firmei curente, în același UM sau în altul, cu cod sau fără: rândul general rămâne al
    /// celorlalte firme, neschimbat.
    /// </summary>
    [Theory]
    [InlineData("AB-1")]
    [InlineData(null)]
    public async Task A_general_row_is_corrected_only_here_while_another_company_has_its_own_rows(string? code)
    {
        var sender = await NewSender();
        var ((wrong, piece), (right, _), (last, _)) = (await NewStockItem(), await NewStockItem(), await NewStockItem());
        var box = await UnitOf(last, piece, 12m);
        var line = Named("Abonament", code: code, unit: "ANN");
        await Send(Match(await Import(sender, line), wrong, piece));
        await Send(new SaveSupplierItem(null, sender.Id, wrong, false, "ZZ-9", "Mentenanță", null, piece, null, null, null, false, null, 1, true, null), companyId: Database.OtherCompanyId);

        foreach (var (item, uom) in new[] { (right, piece), (last, box), (wrong, piece) })
        {
            await Send(Match(await Import(sender, line), item, uom));
            var here = (await Import(sender, line)).Lines.Single();
            Assert.Equal((item, uom), (here.ItemVariantId!.Value, here.UomId!.Value));
            Assert.Equal((wrong, piece, MatchConfidence.Certain), await There(sender, line));
        }

        // Rândul general, cel scris al celeilalte firme și ultimul al firmei curente; celelalte două, învățate aici, s-au dezactivat.
        Assert.Equal((3, 2), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>Articolul unei singure firme, ținut minte, nu ajunge pe liniile celorlalte: ele nu îl au în nomenclator.</summary>
    [Fact]
    public async Task An_item_of_one_company_is_remembered_only_for_the_current_one()
    {
        var sender = await NewSender();
        var (item, uom) = await ServiceItem();
        await Execute("UPDATE i SET OwnerCompanyId = @CompanyId FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { Database.CompanyId, item });
        // Denumire numai a testului: una ținută minte și de altul, la furnizorul lui, ar fi propusă aici (pasul „aceeași denumire la alt furnizor”).
        var line = Named("Abonament numai al firmei", code: "AB-1", unit: "ANN");

        await Send(Match(await Import(sender, line), item, uom));

        Assert.Equal(item, (await Import(sender, line)).Lines.Single().ItemVariantId);
        Assert.Equal((null, null, MatchConfidence.None), await There(sender, line));
    }

    /// <summary>
    /// Linia corectată pe un rând scris numai pentru firma curentă trece pe el numai aici: rândul învățat general rămâne al celorlalte firme. Corectată apoi pe un articol fără rând
    /// al firmei, se mută din nou pentru toate.
    /// </summary>
    [Theory]
    [InlineData("AB-1")]
    [InlineData(null)]
    public async Task A_line_corrected_to_a_row_of_the_company_keeps_the_general_row_for_the_others(string? code)
    {
        var sender = await NewSender();
        var ((general, piece), (own, _), (last, _)) = (await NewStockItem(), await NewStockItem(), await NewStockItem());
        var (generalBox, lastBox) = (await UnitOf(general, piece, 12m), await UnitOf(last, piece, 12m));
        var line = Named("Abonament", code: code, unit: "ANN");
        async Task<int?> Here() => (await Import(sender, line)).Lines.Single().ItemVariantId;

        await Send(Match(await Import(sender, line), general, generalBox));
        Assert.Equal((general, generalBox, MatchConfidence.Certain), await There(sender, line));
        await Send(new SaveSupplierItem(null, sender.Id, own, false, code, "Abonament", null, piece, null, null, null, false, null, 1, true, null));

        await Send(Match(await Import(sender, line), own, piece));
        Assert.Equal(own, await Here());
        Assert.Equal((general, generalBox, MatchConfidence.Certain), await There(sender, line));

        await Send(Match(await Import(sender, line), last, lastBox));
        Assert.Equal(last, await Here());
        Assert.Equal((last, lastBox, MatchConfidence.Certain), await There(sender, line));
        Assert.Equal((2, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>Un rând ținut minte din două unități ale furnizorului o pierde numai pe cea corectată; rămas fără niciuna, se dezactivează. La fel rândul învățat înainte de R312.</summary>
    [Theory]
    [InlineData("MNT-1")]
    [InlineData(null)]
    public async Task A_row_remembered_from_two_units_loses_only_the_corrected_one(string? code)
    {
        var sender = await NewSender();
        var ((kept, _), (other, piece)) = (await ServiceItem(), await NewStockItem());
        var box = await UnitOf(other, piece, 12m);
        EInvoiceXmlLine Line(string unit) => Named("Mentenanță", code: code, unit: unit);
        async Task<int?[]> Next(params string[] units) => [.. (await Import(sender, [.. units.Select(Line)])).Lines.Select(l => l.ItemVariantId)];

        await Send(Match(await Import(sender, Line("H87"), Line("MON")), kept));
        Assert.Equal(1, await CatalogRows(sender));
        await Send(Match(await Import(sender, Line("H87")), other, box));
        Assert.Equal([other, kept], await Next("H87", "MON"));
        // A treia unitate, ținută minte pe primul articol, intră pe rândul lui.
        await Send(Match(await Import(sender, Line("HUR")), kept));
        Assert.Equal([other, kept, kept], await Next("H87", "MON", "HUR"));
        Assert.Equal((2, 0), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
        // Ambele unități rămase, corectate: rândul nu mai e al niciunei linii.
        await Send(Match(await Import(sender, Line("MON"), Line("HUR")), other, box));
        Assert.Equal([other, other, other], await Next("H87", "MON", "HUR"));
        Assert.Equal((1, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));

        // Rândul învățat înainte de R312 nu are unități: e al oricărei linii cu codul sau denumirea lui, deci corectarea îl înlocuiește.
        await Execute("DELETE u FROM purch.SupplierItemUnit AS u JOIN purch.SupplierItem AS s ON s.Id = u.SupplierItemId WHERE s.PartnerId = @Id", new { sender.Id });
        Assert.Equal([other], await Next("H87"));
        await Send(Match(await Import(sender, Line("H87")), kept));
        Assert.Equal([kept], await Next("H87"));
        Assert.Equal((1, 2), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>Linia ținută minte cât rândul ei vechi era oprit din catalog rămâne la rândul nou și după ce cel vechi se pornește la loc.</summary>
    [Fact]
    public async Task A_row_started_again_from_the_catalog_does_not_take_the_line_back()
    {
        var sender = await NewSender();
        var ((old, uom), (current, piece)) = (await ServiceItem(), await NewStockItem());
        var box = await UnitOf(current, piece, 12m);
        var line = Named("Arhivare", code: "AR-2", unit: "ANN");
        await Send(Match(await Import(sender, line), old, uom));
        var row = await Query<int>("SELECT Id FROM purch.SupplierItem WHERE PartnerId = @Id", new { sender.Id });
        await Send(new SetSupplierItemActive(row, false));
        await Send(Match(await Import(sender, line), current, box));

        await Send(new SetSupplierItemActive(row, true));
        Assert.Equal((2, 0), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
        Assert.Equal(current, (await Import(sender, line)).Lines.Single().ItemVariantId);
    }

    /// <summary>Două învățări simultane ale aceluiași furnizor merg pe rând: linia rămâne pe un singur rând, al celei din urmă.</summary>
    [Fact]
    public async Task Two_users_remembering_the_same_line_together_leave_it_on_one_row()
    {
        var sender = await NewSender();
        var ((first, uom), (second, piece)) = (await ServiceItem(), await NewStockItem());
        var box = await UnitOf(second, piece, 12m);
        var item = await Import(sender, Named("Arhivare", code: "AR-1"));
        var together = await WhileOpen("""
            DECLARE @Lines purch.SupplierItemLearnList;
            INSERT INTO @Lines (LineNumber, SellerCode, SupplierName, SupplierNameSearch, SupplierUomCode) VALUES (1, N'AR-1', N'Arhivare', N'arhivare', N'H87');
            EXEC purch.usp_SupplierItem_Learn @CompanyId = @CompanyId, @PartnerId = @Id, @ItemVariantId = @first, @UomId = @uom, @Lines = @Lines, @ActorId = 1;
            """, new { Database.CompanyId, sender.Id, first, uom }, () => Send(Match(item, second, box)));
        await together;
        Assert.Equal((1, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
        Assert.Equal((second, box), await Query<(int, int)>("""
            SELECT s.ItemVariantId, s.PurchaseUomId FROM purch.SupplierItemUnit AS u JOIN purch.SupplierItem AS s ON s.Id = u.SupplierItemId WHERE s.PartnerId = @Id
            """, new { sender.Id }));
    }

    /// <summary>
    /// Învățarea nu parcurge catalogul altor furnizori: cât una nu e confirmată la un furnizor, la altul, cu același articol, se lucrează mai departe. Furnizorul dintre ei ține
    /// deoparte vecinul din index, pe care blocarea de interval îl așteaptă.
    /// </summary>
    [Fact]
    public async Task Remembering_at_one_supplier_does_not_hold_another_one()
    {
        var (sender, between, other) = (await NewSender(), await NewSender(), await NewSender());
        var (item, uom) = await ServiceItem();
        var line = Named("Arhivare", code: "AR-1");
        await Send(Match(await Import(sender, line), item, uom));
        await Send(Match(await Import(between, line), item, uom));
        await using var connection = new SqlConnection(Database.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await connection.ExecuteAsync("""
            DECLARE @Lines purch.SupplierItemLearnList;
            INSERT INTO @Lines (LineNumber, SellerCode, SupplierName, SupplierNameSearch, SupplierUomCode) VALUES (1, N'AR-2', N'Copiere', N'copiere', N'H87');
            EXEC purch.usp_SupplierItem_Learn @CompanyId = @CompanyId, @PartnerId = @Id, @ItemVariantId = @item, @UomId = @uom, @Lines = @Lines, @ActorId = 1;
            """, new { Database.CompanyId, other.Id, item, uom }, transaction);

        await Execute("""
            SET LOCK_TIMEOUT 5000;
            BEGIN TRAN;
            DECLARE @Lines purch.SupplierItemLearnList;
            INSERT INTO @Lines (LineNumber, SellerCode, SupplierName, SupplierNameSearch, SupplierUomCode) VALUES (1, N'AR-1', N'Arhivare', N'arhivare', N'MON');
            EXEC purch.usp_SupplierItem_Learn @CompanyId = @CompanyId, @PartnerId = @Id, @ItemVariantId = @item, @UomId = @uom, @Lines = @Lines, @ActorId = 1;
            COMMIT;
            """, new { Database.CompanyId, sender.Id, item, uom });
        await transaction.RollbackAsync(Ct);
        Assert.Equal((1, 0), (await CatalogRows(sender), await CatalogRows(other)));
    }

    /// <summary>Unitatea furnizorului fără corespondent la noi, cu denumirea schimbată lunar: UM-ul corectat ține și luna următoare, iar codul rămâne cu un singur rând.</summary>
    [Fact]
    public async Task A_corrected_unit_is_kept_when_the_name_changes_every_month()
    {
        var sender = await NewSender();
        var (item, piece) = await NewStockItem();
        var other = await UnitOf(item, piece, 60m);
        await Send(Match(await Import(sender, Named("Abonament decembrie", code: "AB-1", unit: "ANN")), item, piece));
        await Send(Match(await Import(sender, Named("Abonament ianuarie", code: "AB-1", unit: "ANN")), item, other));

        var february = (await Import(sender, Named("Abonament februarie", code: "AB-1", unit: "ANN"))).Lines.Single();
        Assert.Equal((item, other, MatchConfidence.Certain), (february.ItemVariantId!.Value, february.UomId!.Value, (MatchConfidence)february.Confidence));
        Assert.Equal((1, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));
    }

    /// <summary>Codul de bare ajunge în rândul învățat, fie că vine pe altă linie cu același cod sau aceeași denumire, fie că apare abia pe o factură următoare.</summary>
    [Theory]
    [InlineData("COD-3")]
    [InlineData(null)]
    public async Task The_barcode_of_a_line_completes_the_learned_row(string? code)
    {
        var (sender, other) = (await NewSender(), await NewSender());
        var (item, uom) = await ServiceItem();
        var gtin = Random.Shared.NextInt64(10_000_000_000_000, 99_999_999_999_999).ToString(CultureInfo.InvariantCulture);
        IncomingLine Line(string? barcode) => new(code, null, barcode, "Toner negru", "H87", 1m, 100m, null);
        Task Remember(Sender s, params IncomingLine[] lines) => InTransaction(services =>
            services.GetRequiredService<ISupplierCatalog>().RememberAsync(Database.CompanyId, s.Id, lines, new MatchMemory(item, uom), Ct));
        Task<string?> Barcode(Sender s) => Query<string?>("SELECT Gtin FROM purch.SupplierItem WHERE PartnerId = @Id AND IsActive = 1", new { s.Id });

        await Remember(sender, Line(null), Line(gtin));
        Assert.Equal(gtin, await Barcode(sender));
        await Remember(other, Line(null));
        Assert.Null(await Barcode(other));
        await Remember(other, Line(gtin));
        Assert.Equal(gtin, await Barcode(other));
    }

    /// <summary>Articolul dezactivat din fișa lui (varianta rămâne activă) nu se mai alege pe linie, nici ținut minte; altfel ar bloca abia factura.</summary>
    [Fact]
    public async Task An_inactive_item_is_refused_on_the_line_and_in_the_catalog()
    {
        var sender = await NewSender();
        var (item, uom) = await ServiceItem();
        var invoice = await Import(sender, Named("Mochetă"));
        var rule = new SaveMatchRule(null, sender.Id, "Covor*", item, 100, null, null, true, null);
        var written = await Send(rule);
        await Execute("UPDATE i SET IsActive = 0 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        foreach (var remember in new[] { false, true })
        {
            var refused = await Refused(() => Send(Match(invoice, item, remember: remember)));
            Assert.Equal(("PURCH_INVALID_REFERENCE", ErpErrorKind.Validation), (refused.Code, refused.Kind));
        }

        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(rule with { Pattern = "Mochetă*" }))).Code);
        // Regula veche a articolului se poate opri, dar nu porni la loc.
        rule = rule with { Id = written.Id, IsActive = false, RowVersion = written.RowVersion };
        written = await Send(rule);
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(rule with { IsActive = true, RowVersion = written.RowVersion }))).Code);
        Assert.Equal(53015, (await Assert.ThrowsAsync<SqlException>(() => InTransaction(services => services.GetRequiredService<ISupplierCatalog>().RememberAsync(Database.CompanyId,
            sender.Id, [new IncomingLine(null, null, null, "Mochetă", "H87", 1m, 100m, null)], new MatchMemory(item, uom), Ct)))).Number);
        Assert.Equal((0, null), (await CatalogRows(sender), (await Send(new GetInboxItem(invoice.Header.Id))).Lines.Single().ItemVariantId));
    }

    [Fact]
    public async Task A_wrong_unit_is_corrected_in_place_and_a_second_unit_of_the_same_code_stays()
    {
        var sender = await NewSender();
        var (item, piece) = await NewStockItem();
        var box = await UnitOf(item, piece, 12m);
        await Send(Match(await Import(sender, Named("Apă 0,5 l", code: "AP-1")), item, piece));
        // Aceeași linie, corectată la cutie: rândul la bucată face loc.
        await Send(Match(await Import(sender, Named("Apă 0,5 l", code: "AP-1")), item, box));
        Assert.Equal(box, (await Import(sender, Named("Apă 0,5 l", code: "AP-1"))).Lines.Single().UomId);
        Assert.Equal((1, 1), (await CatalogRows(sender), await CatalogRows(sender, active: false)));

        // Codul trimis în altă unitate, potrivit și el, rămâne lângă rândul la cutie.
        await Send(new SaveUomMap(null, sender.Id, "PK", item, piece, null));
        await Send(Match(await Import(sender, Named("Apă 0,5 l", code: "AP-1", unit: "PK")), item, piece));
        Assert.Equal(2, await CatalogRows(sender));
        Assert.Equal([box, piece], (await Import(sender, Named("Apă 0,5 l", code: "AP-1"), Named("Apă 0,5 l", code: "AP-1", unit: "PK"))).Lines.Select(l => l.UomId!.Value));
    }

    /// <summary>Corespondența generală a unității furnizorului vine pe linie, pentru articolul nou creat din ea; cea a unei variante și cea a altui furnizor nu.</summary>
    [Fact]
    [Trait("Criteriu", "R314")]
    public async Task The_unit_map_of_the_supplier_comes_with_the_line()
    {
        var (sender, other) = (await NewSender(), await NewSender());
        var (item, piece) = await NewStockItem();
        var box = await UnitOf(item, piece, 12m);
        await Send(new SaveUomMap(null, sender.Id, "h87", null, box, null));
        await Send(new SaveUomMap(null, sender.Id, "H87", item, piece, null));
        await Send(new SaveUomMap(null, sender.Id, "KGM", item, box, null));
        EInvoiceXmlLine[] lines = [Named("Apă la bax"), Named("Apă la kilogram", unit: "KGM")];

        Assert.Equal([box, null], (await Import(sender, lines)).Lines.Select(l => l.SupplierUomId));
        Assert.Equal([null, null], (await Import(other, lines)).Lines.Select(l => l.SupplierUomId));
    }

    [Fact]
    public async Task A_match_won_by_another_step_is_refused_whole_with_its_reason()
    {
        var sender = await NewSender();
        var ((general, _), (precise, uom)) = (await ServiceItem(), await ServiceItem());
        await Send(new SaveMatchRule(null, sender.Id, "Mentenanță*", general, 100, null, null, true, null));
        var item = await Import(sender, Named("Mentenanță lift"));
        Assert.Equal((general, MatchStep.NameRule, MatchConfidence.Certain), Found(item.Lines.Single()));

        // Denumirea vine după reguli: ținută minte așa, factura următoare ar merge tot pe articolul regulii.
        var refused = await Refused(() => Send(Match(item, precise)));
        Assert.Equal((InboxErrorCodes.MatchNotKept, ErpErrorKind.Conflict), (refused.Code, refused.Kind));
        Assert.Equal(0, await CatalogRows(sender));
        Assert.Equal(general, (await Send(new GetInboxItem(item.Header.Id))).Lines.Single().ItemVariantId);
        // Un tipar mai precis, la aceeași prioritate, câștigă în fața regulii generale.
        await Send(Match(item, precise, pattern: "Mentenanță lift*"));
        Assert.Equal(precise, (await Import(sender, Named("Mentenanță lift ianuarie"))).Lines.Single().ItemVariantId);
        Assert.Equal(general, (await Import(sender, Named("Mentenanță poartă"))).Lines.Single().ItemVariantId);

        // Rândul scris de om în catalog nu se schimbă din inbox.
        await Send(new SaveSupplierItem(null, sender.Id, general, false, "MN-9", "Revizie", null, uom, null, null, null, false, null, 1, true, null));
        var written = await Import(sender, Named("Revizie", code: "MN-9"));
        Assert.Equal("PURCH_SUPPLIER_ITEM_DUPLICATE", (await Refused(() => Send(Match(written, precise, uom)))).Code);
        Assert.Equal(general, (await Import(sender, Named("Revizie", code: "MN-9"))).Lines.Single().ItemVariantId);
        // Nici regula pusă peste el pe același articol nu se ține minte: codul câștigă, iar centrul de cost n-ar ajunge pe factura următoare.
        var costCenter = await CostCenter();
        Assert.Contains("după cod", (await Refused(() => Send(Match(written, general, uom, pattern: "Revizie*", costCenter: costCenter)))).Message);
        // La fel sub o regulă cu prioritate mai bună și alt centru de cost.
        await Send(new SaveMatchRule(null, sender.Id, "Ascensor*", general, 1, null, null, true, null));
        var lift = await Import(sender, Named("Ascensor scara B"));
        Assert.Contains("alt centru de cost", (await Refused(() => Send(Match(lift, general, uom, pattern: "Ascensor scara*", costCenter: costCenter)))).Message);
        Assert.Equal(["Ascensor*", "Mentenanță lift*", "Mentenanță*"], (await Send(new GetMatchRules(sender.Id))).Select(r => r.Pattern).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_default_item_of_the_supplier_is_an_expense_and_takes_the_unknown_lines_last()
    {
        var sender = await NewSender();
        var ((expense, uom), (goods, _), (known, _)) = (await ServiceItem(), await NewStockItem(), await ServiceItem());
        SaveSupplierTerms Terms(int? defaultItem, byte[]? version = null) => new(sender.Id, "RON", 30, null, 7, null, null, null, null, null, null, null, null, null, null, 1, null,
            null, null, null, false, null, false, null, null, version, DefaultItemVariantId: defaultItem);
        Assert.Equal("PURCH_INVALID_DATA", (await Refused(() => Send(Terms(goods)))).Code);
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(Terms(int.MaxValue)))).Code);
        var saved = await Send(Terms(expense, (await Send(new GetSupplierTerms(sender.Id))).RowVersion));
        var terms = await Send(new GetSupplierTerms(sender.Id));
        Assert.Equal(expense, terms.DefaultItemVariantId);
        Assert.Contains((await Send(new GetSupplierTermsList())), t => t.PartnerId == sender.Id && t.DefaultItemVariantId == expense && t.DefaultItemLabel == terms.DefaultItemLabel);

        await Send(Match(await Import(sender, Named("Servicii de curățenie lunară")), known));
        var item = await Import(sender, Named("Servicii de curățenie lunară"), Named("Detergent ocazional", unit: "XPP"));
        Assert.Equal([(known, MatchStep.CatalogName, MatchConfidence.Certain), (expense, MatchStep.SupplierDefaultItem, MatchConfidence.Certain)], item.Lines.Select(Found));
        Assert.Equal((InboxStatus.Ready, uom), (item.Header.Status, item.Lines[1].UomId!.Value));
        // Propunerea rămâne propunere: articolul implicit nu o înlocuiește.
        var proposed = await Import(sender, Named("Servicii de curățenie lunară, supliment"));
        Assert.Equal((InboxStatus.PartiallyMatched, (known, MatchStep.CatalogNamePartial, MatchConfidence.Probable)), (proposed.Header.Status, Found(proposed.Lines.Single())));

        // Articolul dezactivat din fișa lui nu se mai aplică și nu se mai poate salva, deși varianta lui rămâne activă.
        const string setActive = "UPDATE i SET IsActive = @on FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id IN (@expense, @known)";
        await Execute(setActive, new { on = false, expense, known });
        Assert.All((await Import(sender, Named("Detergent ocazional"), Named("Servicii de curățenie lunară"))).Lines, l => Assert.Null(l.ItemVariantId));
        Assert.Equal("PURCH_INVALID_REFERENCE", (await Refused(() => Send(Terms(expense, saved.RowVersion)))).Code);

        await Execute(setActive, new { on = true, expense, known });
        Assert.Equal(expense, (await Import(sender, Named("Detergent ocazional"))).Lines.Single().ItemVariantId);
        await Send(Terms(null, saved.RowVersion));
        Assert.Null((await Import(sender, Named("Detergent ocazional"))).Lines.Single().ItemVariantId);
    }

    /// <summary>Codul repetat pe factură face un singur rând; codul și denumirea mai lungi decât coloanele lor se țin minte după denumire, cât încape.</summary>
    [Fact]
    public async Task Repeated_and_very_long_codes_and_names_are_remembered_and_an_inactive_item_matches_nothing()
    {
        var sender = await NewSender();
        var (item, _) = await ServiceItem();
        var (code, longCode, longName) = (Unique("SV-"), new string('9', 70), $"Servicii {new string('x', 380)}");
        EInvoiceXmlLine[] lines = [Named("Cablu 5 m", code: code), Named("Cablu 10 m", code: code), Named("Consultanță", code: longCode), Named(longName)];
        await Send(Match(await Import(sender, lines), item));
        Assert.Equal(3, await CatalogRows(sender));
        Assert.Equal(1, await Query<int>("SELECT COUNT(*) FROM purch.SupplierItem WHERE PartnerId = @Id AND SupplierCode IS NOT NULL", new { sender.Id }));

        var next = await Import(sender, lines);
        Assert.Equal([MatchStep.SupplierCodeAndUom, MatchStep.SupplierCodeAndUom, MatchStep.CatalogName, MatchStep.CatalogName], next.Lines.Select(l => (MatchStep)l.MatchStep!.Value));
        Assert.All(next.Lines, l => Assert.Equal((item, MatchConfidence.Certain), (l.ItemVariantId!.Value, (MatchConfidence)l.Confidence)));

        await Send(Match(await Import(sender, Named("Audit energetic")), item, pattern: "Audit*"));
        await Execute("UPDATE i SET IsActive = 0 FROM core.Item AS i JOIN core.ItemVariant AS v ON v.ItemId = i.Id WHERE v.Id = @item", new { item });
        Assert.All((await Import(sender, [.. lines, Named("Audit intern")])).Lines, l => Assert.Null(l.ItemVariantId));
    }

    [Fact]
    public async Task The_same_name_at_another_supplier_is_only_proposed_and_a_proposal_is_not_registered()
    {
        var (other, third, sender) = (await NewSender(), await NewSender(), await NewSender());
        var ((item, _), (different, _)) = (await ServiceItem(), await ServiceItem());
        var name = Unique("Hârtie copiator ");
        await Send(Match(await Import(other, Named(name)), item));

        var proposed = await Import(sender, Named(name.ToUpperInvariant()));
        Assert.Equal((InboxStatus.PartiallyMatched, (item, MatchStep.OtherSupplierName, MatchConfidence.Probable)), (proposed.Header.Status, Found(proposed.Lines.Single())));
        Assert.Equal(InboxErrorCodes.LineUnmatched, (await Refused(() => Send(new RegisterInboxItem(proposed.Header.Id)))).Code);

        // Doi furnizori cu articole diferite: nimic de propus; rândul altei firme nu se vede.
        await Send(Match(await Import(third, Named(name)), different));
        Assert.Null((await Import(sender, Named(name))).Lines.Single().ItemVariantId);
        await Execute("UPDATE purch.SupplierItem SET CompanyId = @OtherCompanyId WHERE PartnerId = @Id", new { Database.OtherCompanyId, third.Id });
        Assert.Equal(item, (await Import(sender, Named(name))).Lines.Single().ItemVariantId);

        Assert.Equal(InboxStatus.Ready, (await Send(Match(proposed, item))).Header.Status);
        Assert.Equal(item, (await Registered(await Send(new GetInboxItem(proposed.Header.Id)))).Lines.Single().ItemVariantId);
    }

    [Fact]
    public async Task Goods_without_a_source_and_credit_notes_do_not_become_ready_from_their_expense_lines()
    {
        var sender = await NewSender();
        var ((expense, _), (goods, _)) = (await ServiceItem(), await NewStockItem());
        await Send(Match(await Import(sender, Named("Transport la adresă")), expense));
        await Send(Match(await Import(sender, Named("Marfă fără NIR")), goods));

        Assert.Equal(InboxStatus.Ready, (await Import(sender, Named("Transport la adresă"))).Header.Status);
        var mixed = await Import(sender, Named("Transport la adresă"), Named("Marfă fără NIR"));
        Assert.All(mixed.Lines, l => Assert.Equal(MatchConfidence.Certain, (MatchConfidence)l.Confidence));
        Assert.Equal(InboxStatus.PartiallyMatched, mixed.Header.Status);

        // Nota de credit se face din factura ei: cu ciorna automată pornită rămâne în inbox și nu oprește importul.
        await AutoDraft(true);
        try
        {
            Assert.Equal(InboxStatus.PartiallyMatched, (await Import(sender, "381", Named("Transport la adresă"))).Header.Status);
        }
        finally
        {
            await AutoDraft(false);
        }
    }
}
