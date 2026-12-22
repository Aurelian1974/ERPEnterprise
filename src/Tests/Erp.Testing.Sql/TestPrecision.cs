using Erp.Core.Contracts;

namespace Erp.Testing.Sql;

/// <summary>
/// Precizia implicita a firmei (politica livrata): pret 4, cantitate 3, valoare 2 zecimale (seed-ul 06_PrecisionPolicies.sql, STANDARD), jumatatea departe
/// de zero. Comuna proiectelor de teste, pentru calculele care primesc precizia de la apelant (NET-14).
/// </summary>
public static class TestPrecision
{
    public static readonly PrecisionInfo Default = new(4, 3, 2, MidpointRounding.AwayFromZero);

    /// <summary>Aceeasi politica, cu jumatatea la par: pentru testele care arata ca modul firmei e respectat.</summary>
    public static readonly PrecisionInfo ToEven = Default with { Rounding = MidpointRounding.ToEven };
}

/// <summary>Serviciul de precizie cu o politica data, pentru handler-ele testate fara baza.</summary>
public sealed class FixedPrecisionService(PrecisionInfo info) : IPrecisionService
{
    public Task<PrecisionInfo> ResolveAsync(int companyId, int? itemId, int? priceListId, CancellationToken ct) => Task.FromResult(info);

    public decimal RoundPrice(decimal value, PrecisionInfo precision) => PrecisionRounding.Price(value, precision);

    public decimal RoundQuantity(decimal value, PrecisionInfo precision) => PrecisionRounding.Quantity(value, precision);

    public decimal RoundAmount(decimal value, PrecisionInfo precision) => PrecisionRounding.Amount(value, precision);
}
