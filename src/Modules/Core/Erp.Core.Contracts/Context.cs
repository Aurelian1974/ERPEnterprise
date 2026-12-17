using System.Data.Common;

namespace Erp.Core.Contracts;

/// <summary>Contextul cererii curente: utilizator, firma, corelare, permisiuni (02.01, 6).</summary>
public interface ICurrentContext
{
    bool IsAuthenticated { get; }

    int UserId { get; }

    /// <summary>Firma curenta; 0 = nicio firma aleasa (de exemplu inainte de crearea firmelor).</summary>
    int CompanyId { get; }

    Guid CorrelationId { get; }

    /// <summary>Antetul Idempotency-Key al cererii, daca exista (4.1).</summary>
    string? IdempotencyKey { get; }

    string? IpAddress { get; }

    bool HasPermission(string permission, DimensionRef? scope = null);
}

/// <summary>O valoare de dimensiune (centru de cost, proiect, gestiune), pentru scope-ul permisiunilor.</summary>
public sealed record DimensionRef(string DimensionType, int DimensionValueId);

/// <summary>Conexiunea si tranzactia curenta, furnizate de TransactionBehavior (NET-07).</summary>
public interface IDbSession
{
    DbConnection Connection { get; }

    DbTransaction? Transaction { get; }
}

/// <summary>
/// Tranzactia unei operatii din afara pipeline-ului MediatR (paginile /account/*): mai multe scrieri pe sesiunea cererii, impreuna cu outbox-ul.
/// </summary>
public interface IDbTransactionRunner
{
    /// <summary>Ruleaza <paramref name="work"/> intr-o tranzactie: true = salvare, false sau exceptie = anulare.</summary>
    Task<bool> RunAsync(Func<Task<bool>> work, CancellationToken ct);
}

public static class DbSessionExtensions
{
    /// <summary>
    /// Tranzactia curenta, obligatorie pentru scrierile care trebuie sa fie atomice cu apelantul (consumatorii: efectul si inbox-ul in aceeasi
    /// tranzactie, 02.01, 4.5; SP-03). Fara tranzactie, o eroare la jumatate ar lasa scrierea partiala.
    /// </summary>
    public static DbTransaction RequireTransaction(this IDbSession session) =>
        session.Transaction ?? throw new InvalidOperationException("Operația cere tranzacția apelantului (consumatorul rulează în tranzacția inbox-ului).");
}
