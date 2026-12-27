using Erp.Finance.Application.Declarations;

namespace Erp.Finance.Tests.Declarations;

/// <summary>Recipisa declaratiei depuse (C4.7b): fisierul e PDF, in Base64; altfel eroarea e pe camp (400), nu una neprevazuta (R250).</summary>
public sealed class SubmitTaxReturnValidatorTests
{
    [Theory]
    [Trait("Criteriu", "NET-10")]
    [InlineData(null, null, null)]
    [InlineData("recipisa.pdf", "JVBERi0=", null)]
    [InlineData("recipisa.pdf", "nu e Base64", nameof(SubmitTaxReturn.ReceiptBase64))]
    [InlineData("recipisa.xml", "JVBERi0=", nameof(SubmitTaxReturn.ReceiptFileName))]
    public void The_receipt_is_a_pdf_in_base64(string? fileName, string? content, string? refusedField)
    {
        var result = new SubmitTaxReturnValidator().Validate(new SubmitTaxReturn(1, [1], "INTERNT-1", fileName, content));
        Assert.Equal(refusedField is null ? [] : [refusedField], result.Errors.Select(e => e.PropertyName));
    }
}
