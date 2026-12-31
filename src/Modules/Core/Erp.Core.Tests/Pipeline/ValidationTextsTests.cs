using System.Globalization;
using Erp.Core.Application;
using Erp.Core.Application.Pipeline;
using Erp.Core.Contracts;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Pipeline;

/// <summary>Mesajele regulilor de validare fara mesaj propriu (R260): in romana, cu numele campului si cu pozitia randului, ca utilizatorul sa stie ce corecteaza.</summary>
public sealed class ValidationTextsTests
{
    public ValidationTextsTests() => new ServiceCollection().AddErpMediator();

    private sealed record Row(decimal Qty, string? SupplierUomCode, IReadOnlyList<Row>? Allocations = null);

    private sealed record Trade(string? IncotermPlace, Trade? Next = null);

    private sealed record Request(string? VehicleNo, string? Name, DateOnly EndDate, decimal Amount, byte Status, string? Own, IReadOnlyList<Row>? Lines = null,
        Trade? Trade = null, int Year = 2026);

    private sealed class RowValidator : AbstractValidator<Row>
    {
        public RowValidator()
        {
            RuleFor(x => x.Qty).GreaterThan(0);
            RuleFor(x => x.SupplierUomCode).MaximumLength(3);
            RuleForEach(x => x.Allocations).ChildRules(a => a.RuleFor(x => x.Qty).GreaterThan(0)).When(x => x.Allocations is not null);
        }
    }

    private sealed class RequestValidator : AbstractValidator<Request>
    {
        public RequestValidator()
        {
            RuleFor(x => x.VehicleNo).NotEmpty().Length(2);
            RuleFor(x => x.Name).MaximumLength(5);
            RuleFor(x => x.EndDate).GreaterThanOrEqualTo(new DateOnly(2026, 1, 31));
            RuleFor(x => x.Amount).InclusiveBetween(0.5m, 1234567.25m).OverridePropertyName("AmountRon");
            RuleFor(x => x.Status).LessThanOrEqualTo((byte)3);
            RuleFor(x => x.Own).NotEmpty().WithMessage("Alegeți ceva.");
            RuleForEach(x => x.Lines).SetValidator(new RowValidator()).When(x => x.Lines is not null);
            RuleFor(x => x.Trade!.IncotermPlace).MaximumLength(3).When(x => x.Trade is not null);
            RuleFor(x => x.Trade!.Next!.IncotermPlace).NotEmpty().WithName("Locul ales").When(x => x.Trade?.Next is not null);
            RuleFor(x => x.Year).GreaterThanOrEqualTo(2000).WithErrorCode("CORE_TEST_YEAR");
        }
    }

    private static readonly Request Valid = new("CJ", "Ana", new DateOnly(2026, 1, 31), 1m, 1, "x");

    private static string[] Messages(Request request) =>
        [.. new RequestValidator().Validate(request).Errors.Select(e => AtRow(e.PropertyName, e.ErrorMessage))];

    private static string AtRow(string path, string message) =>
        new ErpValidationException(new Dictionary<string, string[]>(StringComparer.Ordinal) { [path] = [message] }).Errors[path].Single();

    [Fact]
    public void A_rule_without_its_own_message_names_the_field_in_romanian()
    {
        Assert.Empty(Messages(Valid));
        Assert.Equal(["Numărul vehiculului: de completat."], Messages(Valid with { VehicleNo = null }));
        Assert.Equal(["Numărul vehiculului: lungimea trebuie să fie 2, acum e 3."], Messages(Valid with { VehicleNo = "CLJ" }));
        Assert.Equal(["Denumirea: text prea lung; lungimea maximă e 5, acum are 6."], Messages(Valid with { Name = "Marian" }));
        Assert.Equal(["Starea: cel mult 3."], Messages(Valid with { Status = 4 }));
        Assert.Equal(["Alegeți ceva."], Messages(Valid with { Own = null }));
    }

    [Fact]
    public void A_field_of_an_inner_object_has_its_own_name_not_the_whole_path()
    {
        Assert.Equal(["Locul condiției de livrare: text prea lung; lungimea maximă e 3, acum are 4."], Messages(Valid with { Trade = new Trade("Cluj") }));
        Assert.Equal(["Locul ales: de completat."], Messages(Valid with { Trade = new Trade("Cj", new Trade(null)) }));
    }

    [Fact]
    public void A_rule_with_an_error_code_keeps_the_text_of_the_rule() =>
        Assert.Equal(["Anul: cel puțin 2000."], Messages(Valid with { Year = 1999 }));

    [Theory]
    [InlineData("en-US")]
    [InlineData("ro-RO")]
    [InlineData("")]
    public void Numbers_and_dates_are_written_the_romanian_way_in_any_process_culture(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
        try
        {
            Assert.Equal(["Suma în lei: între 0,5 și 1.234.567,25."], Messages(Valid with { Amount = 0 }));
            Assert.Equal(["Data de sfârșit: cel puțin 31.01.2026."], Messages(Valid with { EndDate = new DateOnly(2026, 1, 30) }));
            Assert.Equal(culture, CultureInfo.CurrentCulture.Name);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void A_refused_row_says_which_one_it_is()
    {
        var good = new Row(1, "buc");

        Assert.Equal(
            ["Linia 3: Cantitatea: mai mare decât 0.", "Linia 4: Unitatea de măsură a furnizorului: text prea lung; lungimea maximă e 3, acum are 5."],
            Messages(Valid with { Lines = [good, good, good with { Qty = 0 }, good with { SupplierUomCode = "bucăț" }] }));
        Assert.Equal(
            ["Linia 2, rândul 1: Cantitatea: mai mare decât 0."],
            Messages(Valid with { Lines = [good, good with { Allocations = [good with { Qty = 0 }] }] }));
    }

    [Fact]
    public async Task The_refused_request_keeps_the_field_and_names_every_wrong_row()
    {
        var wrong = new Row(0, "buc");
        var behavior = new ValidationBehavior<Request, int>([new RequestValidator()]);

        var ex = await Assert.ThrowsAsync<ErpValidationException>(() =>
            behavior.Handle(Valid with { Lines = [wrong, wrong] }, _ => Task.FromResult(1), TestContext.Current.CancellationToken));

        Assert.Equal(["Linia 1: Cantitatea: mai mare decât 0."], ex.Errors["lines[0].qty"]);
        Assert.Equal(["Linia 2: Cantitatea: mai mare decât 0."], ex.Errors["lines[1].qty"]);
    }

    [Theory]
    [InlineData("Name", "text")]
    [InlineData("Items[0]", "Rândul 1: text")]
    [InlineData("Header.Lines[9].ItemId", "Linia 10: text")]
    [InlineData("Lines[x].ItemId", "text")]
    [InlineData("lines[2].qty", "Linia 3: text")]
    [InlineData("allocations[1].lines[0]", "Rândul 2, linia 1: text")]
    [InlineData("picks[1].qty", "text")]
    [InlineData("lines[1].picks[0].qty", "Linia 2: text")]
    public void The_row_comes_from_the_path_of_the_field_whoever_refused_it(string path, string expected) => Assert.Equal(expected, AtRow(path, "text"));

    [Fact]
    public void A_rule_without_a_text_never_reaches_the_user_in_english() =>
        Assert.Equal(ValidationTexts.Missing, ValidatorOptions.Global.LanguageManager.GetString("EmailValidator"));
}
