using Dapper;
using Erp.Core.Application;
using Erp.Core.Application.Partners;
using Erp.Core.Contracts;
using Microsoft.Data.SqlClient;

namespace Erp.Core.Tests.Sql;

/// <summary>Detectarea si unirea dublurilor pe SQL Server real (02.01, 3.6 punctul 7).</summary>
public sealed partial class PartnerIntegrationTests
{
    private SavePartner Person(string name, string email) =>
        new(null, Code(), name, 4, null, true, false, null, false, false, false, null, "Str. Gării 1", "Alba Iulia", "AB", "RO", null, null, email,
            null, true, null);

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Duplicate_partners_are_proposed_merged_with_their_children_and_ignored_pairs_disappear()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var keep = await Send(Person($"Dubla Zeta {tag} SRL", $"z{tag}@exemplu.ro"));
        var remove = await Send(Person($"DUBLĂ ZETA {tag} S.R.L.", $"Z{tag}@EXEMPLU.RO"));
        var other = await Send(Person($"Dubla Zeta {tag}", $"altul{tag}@exemplu.ro"));
        await Send(new SavePartnerContact(null, remove.Id, "Ion Pop", "Achiziții", "0722 111 222", null, null, true, null));
        await Send(new SavePartnerBankAccount(null, remove.Id, "RO49AAAA1B31007593840000", "Banca", "RON", true, true, null));

        var pairs = await Send(new FindDuplicates(DuplicateEntity.Partner));
        var pair = Assert.Single(pairs, p => p.FirstId == keep.Id && p.SecondId == remove.Id);
        Assert.Equal("Email,Name", pair.Reasons);
        Assert.Contains(pairs, p => p.FirstId == keep.Id && p.SecondId == other.Id && p.Reasons == "Name");

        await Send(new IgnorePartnerDuplicate(other.Id, keep.Id));
        Assert.DoesNotContain(await Send(new FindDuplicates(DuplicateEntity.Partner)), p => p.FirstId == keep.Id && p.SecondId == other.Id);

        await Send(new MergePartners(keep.Id, remove.Id));
        var kept = await Send(new GetPartner(keep.Id));
        Assert.Equal(("Ion Pop", "RO49AAAA1B31007593840000"), (Assert.Single(kept.Contacts).Name, Assert.Single(kept.BankAccounts).Iban));
        var merged = await Send(new GetPartner(remove.Id));
        Assert.False(merged.IsActive);
        // Evenimentul poarta utilizatorul unificarii (ModifiedBy la consumatori, N5.4); fara el, consumatorii ar scrie pe utilizatorul de sistem.
        await using (var connection = new SqlConnection(database.ConnectionString))
        {
            Assert.Equal(database.AdminId, await connection.QuerySingleAsync<int>("""
                SELECT CAST(JSON_VALUE(Payload, '$.mergedBy') AS int) FROM core.Outbox
                WHERE EventType = N'Erp.Core.Contracts.PartenerUnificat' AND JSON_VALUE(Payload, '$.mergedPartnerId') = CAST(@Id AS nvarchar(20))
                """, new { remove.Id }));
        }

        Assert.DoesNotContain(await Send(new FindDuplicates(DuplicateEntity.Partner)), p => p.SecondId == remove.Id || p.FirstId == remove.Id);
        var again = await Assert.ThrowsAsync<ErpException>(() => Send(new MergePartners(keep.Id, remove.Id)));
        Assert.Equal("CORE_INVALID_REFERENCE", again.Code);
        var noRight = await Assert.ThrowsAsync<ErpException>(() => Send(new FindDuplicates(DuplicateEntity.Partner), without: CorePermissions.PartnerManage));
        Assert.Equal(ErpErrorKind.Forbidden, noRight.Kind);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    [Trait("Criteriu", "R149")]
    public async Task Merging_partners_moves_the_block_of_the_removed_one_onto_the_kept_one()
    {
        // Hotararea lui Aurelian (23.12.2026, R149): blocarea de pe fisa partenerului unit trece pe cel pastrat.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var n = 0;
        async Task<int> New() => (await Send(Person($"Blocat {tag} {++n}", $"b{tag}{n}@exemplu.ro"))).Id;
        async Task<string> MergeAudit(int keepId) => await QueryAsync<string>(
            "SELECT Changes FROM core.AuditEntry WHERE EntityType = N'Core.Partner' AND EntityId = @keepId AND Action = N'Core.Duplicate.Merge';", new { keepId });
        async Task<string?> MergeAuditReason(int keepId) => await QueryAsync<string?>(
            "SELECT JSON_VALUE(Changes, '$.blockReason') FROM core.AuditEntry WHERE EntityType = N'Core.Partner' AND EntityId = @keepId AND Action = N'Core.Duplicate.Merge';",
            new { keepId });

        // 1. Pastratul fara rand de blocare ia masca, motivul si data celui unit; blocarea celui unit ramane pe randul lui.
        var (keep, remove) = (await New(), await New());
        await Send(new SetPartnerBlock(remove, BlockFlags.Sales, "Rău platnic", null));
        var source = await Send(new GetPartnerBlock(remove));
        await Send(new MergePartners(keep, remove));
        var state = await Send(new GetPartnerBlock(keep));
        Assert.Equal((BlockFlags.Sales, "Rău platnic", source.BlockedAt), (state.BlockedFor, state.Reason, state.BlockedAt));
        Assert.Equal((BlockFlags.Sales, "Rău platnic"), ((await Send(new GetPartnerBlock(remove))).BlockedFor, (await Send(new GetPartnerBlock(remove))).Reason));
        var audit = await MergeAudit(keep);
        Assert.Contains($"\"mergedFrom\":{remove}", audit, StringComparison.Ordinal);
        Assert.Contains("\"blockedFor\":1", audit, StringComparison.Ordinal);
        Assert.Equal("Rău platnic", await MergeAuditReason(keep));

        // 2. Pastratul deblocat (rand cu BlockedFor = 0) ia blocarea celui unit.
        (keep, remove) = (await New(), await New());
        var first = await Send(new SetPartnerBlock(keep, BlockFlags.Payments, "Vechi", null));
        await Send(new SetPartnerBlock(keep, 0, null, first.RowVersion));
        await Send(new SetPartnerBlock(remove, BlockFlags.Purchases, "Furnizor în litigiu", null));
        await Sql("UPDATE core.PartnerBlock SET BlockedAt = '2026-01-15T08:30:00' WHERE PartnerId = @remove;", new { remove });
        source = await Send(new GetPartnerBlock(remove));
        await Send(new MergePartners(keep, remove));
        state = await Send(new GetPartnerBlock(keep));
        Assert.Equal((BlockFlags.Purchases, "Furnizor în litigiu", source.BlockedAt), (state.BlockedFor, state.Reason, state.BlockedAt));
        Assert.Equal(new DateTime(2026, 1, 15, 8, 30, 0, DateTimeKind.Utc), state.BlockedAt);

        // 3. Amandoi blocati, cel unit aduce un scop nou cu alt motiv: masca e reuniunea, motivele se alatura (cel mult 300 de caractere),
        //    data blocarii ramane a pastratului.
        (keep, remove) = (await New(), await New());
        var (keepReason, removeReason) = (new string('p', 200), new string('u', 200));
        await Send(new SetPartnerBlock(keep, BlockFlags.Payments, keepReason, null));
        await Send(new SetPartnerBlock(remove, (byte)(BlockFlags.Sales | BlockFlags.Payments), removeReason, null));
        var before = await Send(new GetPartnerBlock(keep));
        await Send(new MergePartners(keep, remove));
        state = await Send(new GetPartnerBlock(keep));
        Assert.Equal(((byte)(BlockFlags.Sales | BlockFlags.Payments), $"{keepReason}; {removeReason}"[..300], before.BlockedAt), (state.BlockedFor, state.Reason, state.BlockedAt));
        Assert.Contains("\"blockedFor\":5", await MergeAudit(keep), StringComparison.Ordinal);
        Assert.Equal(state.Reason, await MergeAuditReason(keep));

        // 3a. Amandoi blocati, scop nou, acelasi motiv: masca e reuniunea, motivul nu se dubleaza.
        (keep, remove) = (await New(), await New());
        await Send(new SetPartnerBlock(keep, BlockFlags.Payments, "Insolvență", null));
        await Send(new SetPartnerBlock(remove, BlockFlags.Sales, "Insolvență", null));
        before = await Send(new GetPartnerBlock(keep));
        await Send(new MergePartners(keep, remove));
        state = await Send(new GetPartnerBlock(keep));
        Assert.Equal(((byte)(BlockFlags.Sales | BlockFlags.Payments), "Insolvență", before.BlockedAt), (state.BlockedFor, state.Reason, state.BlockedAt));

        // 3b. Motive cu perechi surogat (emoji): un caracter, doua unitati UTF-16. Motivul alaturat se taie la 300 de unitati, cat incape
        //     in coloana, nu la 300 de caractere (310 unitati aici), altfel unirea ar pica la scriere.
        (keep, remove) = (await New(), await New());
        (keepReason, removeReason) = (new string('p', 190) + string.Concat(Enumerable.Repeat("\U0001F512", 10)), new string('u', 200));
        await Send(new SetPartnerBlock(keep, BlockFlags.Payments, keepReason, null));
        await Send(new SetPartnerBlock(remove, BlockFlags.Sales, removeReason, null));
        await Send(new MergePartners(keep, remove));
        state = await Send(new GetPartnerBlock(keep));
        Assert.Equal($"{keepReason}; {removeReason}"[..300], state.Reason);

        // 3c. Emoji la coada motivului alaturat: se taie numai cat trebuie (99 de emoji intregi, exact 300 de unitati), fara jumatate de pereche.
        (keep, remove) = (await New(), await New());
        (keepReason, removeReason) = (new string('p', 100), string.Concat(Enumerable.Repeat("\U0001F512", 120)));
        await Send(new SetPartnerBlock(keep, BlockFlags.Payments, keepReason, null));
        await Send(new SetPartnerBlock(remove, BlockFlags.Sales, removeReason, null));
        await Send(new MergePartners(keep, remove));
        state = await Send(new GetPartnerBlock(keep));
        Assert.Equal($"{keepReason}; " + string.Concat(Enumerable.Repeat("\U0001F512", 99)), state.Reason);
        Assert.Equal(300, state.Reason!.Length);

        // Blocarea nu se mai salveaza pe partenerul unit: n-ar avea efect, citirile urmeaza partenerul pastrat (R204).
        var onMerged = await Assert.ThrowsAsync<ErpException>(() => Send(new SetPartnerBlock(remove, 0, null, null)));
        Assert.Equal("CORE_INVALID_REFERENCE", onMerged.Code);

        // 4. Cel unit nu aduce niciun scop nou: randul pastratului ramane neatins, iar auditul unirii nu pomeneste blocarea.
        (keep, remove) = (await New(), await New());
        await Send(new SetPartnerBlock(keep, (byte)(BlockFlags.Sales | BlockFlags.Purchases), "Al păstratului", null));
        await Send(new SetPartnerBlock(remove, BlockFlags.Sales, "Al eliminatului", null));
        before = await Send(new GetPartnerBlock(keep));
        await Send(new MergePartners(keep, remove));
        state = await Send(new GetPartnerBlock(keep));
        Assert.Equal(((byte)(BlockFlags.Sales | BlockFlags.Purchases), "Al păstratului"), (state.BlockedFor, state.Reason));
        Assert.Equal(before.BlockRowVersion, state.BlockRowVersion);
        Assert.DoesNotContain("blockedFor", await MergeAudit(keep), StringComparison.Ordinal);

        // 5. Cel unit neblocat: pastratul ramane fara blocare.
        (keep, remove) = (await New(), await New());
        await Send(new MergePartners(keep, remove));
        state = await Send(new GetPartnerBlock(keep));
        Assert.Equal(0, state.BlockedFor);
        Assert.Null(state.BlockRowVersion);
    }

    /// <summary>
    /// R159: motivele alaturate de la oricare apelant: cel mult lungimea ceruta (unitati UTF-16), fara jumatate de emoji la coada, fara un motiv intreg repetat;
    /// un motiv care numai incepe la fel ramane.
    /// </summary>
    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task Joined_block_reasons_fit_the_length_asked_for_and_keep_every_whole_reason_once()
    {
        const string Lock = "\U0001F512";
        var (p100, p190, u200) = (new string('p', 100), new string('p', 190), new string('u', 200));
        foreach (var (kept, merged, length, expected) in new (string?, string?, int, string?)[]
        {
            (p100, u200, 300, $"{p100}; {u200}"[..300]),
            (p190 + Lock + Lock, u200, 300, $"{p190}{Lock}{Lock}; {u200}"[..300]),
            (p100, new string('u', 197) + Lock + "x", 300, $"{p100}; {new string('u', 197)}"),
            (p100, u200, 500, $"{p100}; {u200}"),
            ("Litigiu 12", "Litigiu 1", 300, "Litigiu 12; Litigiu 1"),
            ("Litigiu", "Cont greșit; Litigiu", 300, "Cont greșit; Litigiu"),
            ("Cont greșit; Litigiu", "Litigiu", 300, "Cont greșit; Litigiu"),
            ("Litigiu", null, 300, "Litigiu"),
            (null, "Litigiu", 300, "Litigiu"),
            ("", "Litigiu", 300, "Litigiu"),
            ("Litigiu", "", 300, "Litigiu"),
        })
        {
            Assert.Equal(expected, await QueryAsync<string?>("SELECT core.fn_BlockReasonJoin(@kept, @merged, @length);", new { kept, merged, length }));
        }
    }

    private async Task<T> QueryAsync<T>(string sql, object parameters)
    {
        await using var connection = new SqlConnection(database.ConnectionString);
        return await connection.QuerySingleAsync<T>(sql, parameters);
    }

    [Fact]
    [Trait("Criteriu", "02.01-3.6")]
    public async Task A_person_and_a_company_are_never_proposed_or_merged_as_duplicates_and_each_keeps_its_fiscal_code()
    {
        // Hotararea lui Aurelian (18.12.2026, R156): o persoana fizica nu se uneste cu o persoana juridica; persoana fizica nu are cod fiscal.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var person = await Send(Person($"Omega {tag}", $"o{tag}@exemplu.ro"));
        var cui = NewFiscalCode();
        var company = await Send(Legal(null, $"Omega {tag}", cui) with { Email = $"o{tag}@exemplu.ro" });

        Assert.DoesNotContain(await Send(new FindDuplicates(DuplicateEntity.Partner)),
            p => (p.FirstId, p.SecondId) == (Math.Min(person.Id, company.Id), Math.Max(person.Id, company.Id)));
        foreach (var (keep, remove) in new[] { (person.Id, company.Id), (company.Id, person.Id) })
        {
            var refused = await Assert.ThrowsAsync<ErpException>(() => Send(new MergePartners(keep, remove)));
            Assert.Equal(("CORE_INVALID_REFERENCE", "O persoană fizică nu se poate uni cu o persoană juridică."), (refused.Code, refused.Message));
        }

        var (p, c) = (await Send(new GetPartner(person.Id)), await Send(new GetPartner(company.Id)));
        Assert.Equal((true, (string?)null, true, cui), (p.IsActive, p.FiscalCode, c.IsActive, c.FiscalCode));
    }
}
