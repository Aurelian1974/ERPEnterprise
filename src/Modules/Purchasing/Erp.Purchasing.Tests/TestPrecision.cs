using Erp.Core.Contracts;

namespace Erp.Purchasing.Tests;

/// <summary>Precizia implicita a firmei (politica livrata): pret 4, cantitate 3, valoare 2 zecimale (seed-ul 06_PrecisionPolicies.sql, STANDARD), jumatatea departe de zero.</summary>
internal static class TestPrecision
{
    public static readonly PrecisionInfo Default = new(4, 3, 2, MidpointRounding.AwayFromZero);
}
