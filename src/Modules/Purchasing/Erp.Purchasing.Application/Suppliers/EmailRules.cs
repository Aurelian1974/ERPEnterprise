using Erp.Core.Contracts;
using FluentValidation;

namespace Erp.Purchasing.Application.Suppliers;

/// <summary>
/// Adresa de email la care pleaca documentele de achizitii (R133, R167): lipsa = adresa din conditiile furnizorului sau din fisa lui; altfel numai adresa,
/// fara nume in fata, ca la trimitere. Aceeasi regula la conditiile furnizorului, la comanda si la cererea de oferta.
/// </summary>
internal static class EmailRules
{
    public static IRuleBuilderOptions<T, string?> OptionalEmail<T>(this IRuleBuilder<T, string?> rule) =>
        rule.MaximumLength(200).WithMessage("Adresa de email are cel mult 200 de caractere.")
            .Must(value => string.IsNullOrWhiteSpace(value) || EmailAddresses.IsValid(value)).WithMessage("Adresa de email nu este validă.");
}
