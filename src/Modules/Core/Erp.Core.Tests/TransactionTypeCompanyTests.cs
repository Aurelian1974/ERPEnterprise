using Erp.Core.Contracts;

namespace Erp.Core.Tests;

/// <summary>Tranzactia aleasa in cerere e refuzata daca apartine altei firme (SP-25; acelasi cod ca 50041, Nucleu 3.6.5).</summary>
public sealed class TransactionTypeCompanyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [Trait("Criteriu", "SP-25")]
    [InlineData(5)]
    [InlineData(null)]
    public async Task A_transaction_of_the_company_or_a_common_one_is_returned(int? owner)
    {
        var found = await new Types(owner).GetForCompanyAsync(1, 5, Ct);
        Assert.Equal(owner, found.CompanyId);
    }

    [Fact]
    [Trait("Criteriu", "SP-25")]
    public async Task A_transaction_of_another_company_is_refused_with_the_code_of_50041()
    {
        var refused = await Assert.ThrowsAsync<ErpException>(() => new Types(6).GetForCompanyAsync(1, 5, Ct));
        Assert.Equal(DocumentLinkErrorCodes.TransactionTypeInactive, refused.Code);
    }

    private sealed class Types(int? owner) : ITransactionTypeService
    {
        public Task<IReadOnlyList<TransactionTypeDto>> ListForUserAsync(int companyId, string documentType, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TransactionTypeDto>>([]);

        public Task<TransactionTypeDto> GetAsync(int id, CancellationToken ct) =>
            Task.FromResult(new TransactionTypeDto(id, owner, "purch", "Purchasing.GoodsReceipt", "GoodsReceipt.Manual", "NIR", "NIR", TransactionMode.Manual,
                null, 0m, true, true, [], false, false, null, false, []));
    }
}
