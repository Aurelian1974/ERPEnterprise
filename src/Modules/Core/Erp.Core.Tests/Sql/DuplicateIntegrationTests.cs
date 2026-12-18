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
