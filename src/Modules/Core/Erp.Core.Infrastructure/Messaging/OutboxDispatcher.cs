using System.Data;
using System.Text.Json;
using Dapper;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure.Data;
using Erp.Licensing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Erp.Core.Infrastructure.Messaging;

/// <summary>
/// Un consumator inregistrat: tipul evenimentului (numele lui complet e EventType din outbox), tipul handler-ului si modulul de licenta
/// caruia ii apartine (02.01, 4.4 pasul 3: consumatorii modulelor nelicentiate nu ruleaza).
/// </summary>
public sealed record IntegrationEventRegistration(Type EventType, Type HandlerType, Func<object, IntegrationEvent, CancellationToken, Task> Invoke,
    string Module)
{
    /// <summary>Numele consumatorului in core.InboxProcessed: handler-ul, stabil intre versiuni cat timp clasa nu se redenumeste.</summary>
    public string Consumer => HandlerType.FullName ?? HandlerType.Name;

    public static IntegrationEventRegistration For<TEvent, THandler>(string? module = null)
        where TEvent : IntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent> =>
        new(typeof(TEvent), typeof(THandler), (handler, evt, ct) => ((THandler)handler).HandleAsync((TEvent)evt, ct), module ?? ModuleOf(typeof(THandler)));

    /// <summary>
    /// Modulul de licenta al unui tip, din numele ansamblului lui (<c>Erp.Finance.Infrastructure</c> → <c>Finance</c>); ansamblurile care nu
    /// numesc un modul cunoscut tin de Core, mereu activ.
    /// </summary>
    public static string ModuleOf(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var parts = (type.Assembly.GetName().Name ?? string.Empty).Split('.');
        return parts.Length >= 2 && string.Equals(parts[0], "Erp", StringComparison.Ordinal) && LicenseModules.Known.Contains(parts[1])
            ? parts[1]
            : LicenseModules.Core;
    }
}

/// <summary>
/// Contextul consumatorilor (02.01, 4.5): utilizatorul de sistem (Id 1), in firma si cu corelarea evenimentului; toate permisiunile,
/// pentru ca evenimentul a fost deja autorizat la sursa.
/// </summary>
public sealed class SystemEventContext : ICurrentContext, ISystemContextScope
{
    public const int SystemUserId = 1;

    public bool IsAuthenticated => true;

    public int CompanyId { get; set; }

    public Guid CorrelationId { get; set; } = Guid.NewGuid();

    public string? IdempotencyKey => null;

    public string? IpAddress => null;

    private int userId = SystemUserId;

    private HashSet<string>? permissions;

    public int UserId => userId;

    /// <summary>Utilizatorul de sistem are toate permisiunile; dupa <see cref="EnterAs"/>, doar pe ale utilizatorului respectiv.</summary>
    public bool HasPermission(string permission, DimensionRef? scope = null) => permissions is null || permissions.Contains(permission);

    public void Enter(int companyId, Guid? correlationId = null)
    {
        CompanyId = companyId;
        CorrelationId = correlationId ?? Guid.NewGuid();
        userId = SystemUserId;
        permissions = null;
    }

    /// <summary>
    /// Ruleaza in continuare ca un utilizator real, cu permisiunile lui (rapoartele programate, A4.3: raportul se vede cu dreptul destinatarului, nu al
    /// sistemului). Doar pentru joburile Worker-ului, intr-un scope dedicat acelei rulari.
    /// </summary>
    public void EnterAs(int companyId, int user, IEnumerable<string> userPermissions, Guid? correlationId = null)
    {
        ArgumentNullException.ThrowIfNull(userPermissions);
        Enter(companyId, correlationId);
        userId = user;
        permissions = [.. userPermissions];
    }
}

/// <summary>Sirul de conexiune al procesatorului (citirea si marcarea lotului, in afara tranzactiilor consumatorilor).</summary>
public sealed record OutboxConnection(string ConnectionString);

/// <summary>Rezultatul unei treceri a procesatorului; Deferred = mesajele care asteapta licenta unui modul (N4.1).</summary>
public sealed record OutboxRunResult(int Fetched, int Delivered, int Retried, int Failed, int Deferred = 0);

public static class OutboxRegistration
{
    /// <summary>
    /// Procesatorul outbox-ului (02.01, 4.5) pentru Worker: sesiunea de date, outbox-ul (consumatorii pot publica la randul lor), contextul
    /// de sistem si procesatorul. Infrastructura modulelor (store-urile folosite de consumatori) se inregistreaza separat.
    /// </summary>
    public static IServiceCollection AddOutboxDispatcher(this IServiceCollection services, string connectionString)
    {
        services.TryAddScoped(_ => new DbSession(connectionString));
        services.TryAddScoped<IDbSession>(sp => sp.GetRequiredService<DbSession>());
        services.TryAddScoped<IOutbox, OutboxWriter>();
        services.TryAddScoped<SystemEventContext>();
        services.TryAddScoped<ICurrentContext>(sp => sp.GetRequiredService<SystemEventContext>());
        services.TryAddScoped<ISystemContextScope>(sp => sp.GetRequiredService<SystemEventContext>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new OutboxConnection(connectionString));
        services.TryAddSingleton<OutboxDispatcher>();
        return services;
    }

    /// <summary>Inregistreaza un consumator de eveniment (02.01, 4.5), rezolvat in scope-ul fiecarei livrari.</summary>
    /// <param name="module">Modulul de licenta; implicit cel din numele ansamblului handler-ului (<see cref="IntegrationEventRegistration.ModuleOf"/>).</param>
    public static IServiceCollection AddIntegrationEventHandler<TEvent, THandler>(this IServiceCollection services, string? module = null)
        where TEvent : IntegrationEvent
        where THandler : class, IIntegrationEventHandler<TEvent>
    {
        services.AddScoped<THandler>();
        services.AddSingleton(IntegrationEventRegistration.For<TEvent, THandler>(module));
        return services;
    }
}

/// <summary>
/// Procesatorul outbox-ului (02.01, 4.5): ia loturi de mesaje scadente (core.usp_Outbox_FetchBatch, READPAST, cu termen), si le livreaza
/// fiecarui consumator inregistrat, fiecare in scope-ul si tranzactia lui, impreuna cu nota din core.InboxProcessed (o singura data, si dupa
/// o oprire fortata intre livrare si marcarea mesajului). Mesajul fara consumatori se marcheaza procesat. La eroare: reincercare dupa 1 min,
/// 5 min, 30 min, 2 h, apoi starea Failed (monitorul de integrari; notificarea Core.OutboxFailed vine cu notificarile).
/// Consumatorii modulelor nelicentiate nu ruleaza (02.01, 4.4 pasul 3): mesajul livrat celorlalti ramane neprocesat, fara sa consume incercari,
/// si se reia la <see cref="LicenseWait"/> (cat reincarcarea licentei), ca dupa activarea modulului sa ajunga si la consumatorii lui.
/// </summary>
public sealed class OutboxDispatcher(IServiceScopeFactory scopes, IEnumerable<IntegrationEventRegistration> registrations, OutboxConnection connection,
    ILicenseInfo license, TimeProvider clock, ILogger<OutboxDispatcher> log)
{
    /// <summary>Dupa cat timp se reia un mesaj care asteapta licenta unui modul (licenta se reincarca la 5 minute).</summary>
    public static readonly TimeSpan LicenseWait = TimeSpan.FromMinutes(5);

    public const int DefaultBatchSize = 100;

    /// <summary>Cat timp un mesaj luat nu e vazut de alt procesor (livrarea unui lot trebuie sa se incheie in acest timp).</summary>
    public const int LeaseSeconds = 300;

    private static readonly TimeSpan[] Backoff = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly ILookup<string, IntegrationEventRegistration> consumers =
        registrations.ToLookup(r => r.EventType.FullName ?? r.EventType.Name, StringComparer.Ordinal);

    public async Task<OutboxRunResult> RunOnceAsync(CancellationToken ct, int batchSize = DefaultBatchSize)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        List<Message> batch;
        await using (var sql = new SqlConnection(connection.ConnectionString))
        {
            batch = (await sql.QueryAsync<Message>(new CommandDefinition("core.usp_Outbox_FetchBatch",
                new { BatchSize = batchSize, LeaseSeconds, Now = now }, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false))
                .ToList();
        }

        int delivered = 0, retried = 0, failed = 0, deferred = 0;
        foreach (var message in batch)
        {
            var (error, waiting) = await DeliverAsync(message, ct).ConfigureAwait(false);
            await using var sql = new SqlConnection(connection.ConnectionString);
            if (error is null && waiting.Count > 0)
            {
                await sql.ExecuteAsync(new CommandDefinition("core.usp_Outbox_Defer", new
                {
                    message.Id, Reason = $"Așteaptă licența modulelor: {string.Join(", ", waiting)}.", NextAttemptAt = clock.GetUtcNow().UtcDateTime + LicenseWait,
                }, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
                deferred++;
                continue;
            }

            if (error is null)
            {
                await sql.ExecuteAsync(new CommandDefinition("core.usp_Outbox_Complete", new { message.Id, Now = clock.GetUtcNow().UtcDateTime },
                    commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
                delivered++;
                continue;
            }

            var final = message.Attempts >= Backoff.Length;
            await sql.ExecuteAsync(new CommandDefinition("core.usp_Outbox_Fail", new
            {
                message.Id, Error = error.Length <= 2000 ? error : error[..2000],
                NextAttemptAt = final ? (DateTime?)null : clock.GetUtcNow().UtcDateTime + Backoff[message.Attempts], Failed = final,
            }, commandType: CommandType.StoredProcedure, cancellationToken: ct)).ConfigureAwait(false);
            if (final)
            {
                failed++;
                log.LogError("Mesajul outbox {Id} ({EventType}) a eșuat definitiv: {Error}", message.Id, message.EventType, error);
            }
            else
            {
                retried++;
                log.LogWarning("Mesajul outbox {Id} ({EventType}) se reia, încercarea {Attempt}: {Error}", message.Id, message.EventType, message.Attempts + 1, error);
            }
        }

        return new OutboxRunResult(batch.Count, delivered, retried, failed, deferred);
    }

    /// <summary>
    /// Livreaza mesajul consumatorilor modulelor active; intoarce prima eroare (null la succes; ceilalti consumatori raman notati) si modulele
    /// nelicentiate ai caror consumatori asteapta.
    /// </summary>
    private async Task<(string? Error, IReadOnlyCollection<string> Waiting)> DeliverAsync(Message message, CancellationToken ct)
    {
        string? firstError = null;
        SortedSet<string>? waiting = null;
        foreach (var registration in consumers[message.EventType])
        {
            if (!license.IsModuleActive(registration.Module))
            {
                (waiting ??= new SortedSet<string>(StringComparer.Ordinal)).Add(registration.Module);
                continue;
            }

            try
            {
                await DeliverToAsync(message, registration, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                firstError ??= $"{registration.Consumer}: {ex.GetType().Name}: {ex.Message}";
            }
        }

        return (firstError, (IReadOnlyCollection<string>?)waiting ?? []);
    }

    private async Task DeliverToAsync(Message message, IntegrationEventRegistration registration, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<SystemEventContext>();
        context.CompanyId = message.CompanyId ?? 0;
        context.CorrelationId = message.CorrelationId;
        var session = services.GetRequiredService<DbSession>();
        await session.BeginAsync(ct).ConfigureAwait(false);
        try
        {
            var claimed = await session.Connection.ExecuteScalarAsync<bool>(new CommandDefinition("core.usp_InboxProcessed_Claim",
                new { message.EventId, registration.Consumer }, session.Transaction, commandType: CommandType.StoredProcedure, cancellationToken: ct))
                .ConfigureAwait(false);
            if (claimed)
            {
                var evt = (IntegrationEvent)(JsonSerializer.Deserialize(message.Payload, registration.EventType, Json)
                    ?? throw new InvalidOperationException("Mesajul outbox nu are conținut."));
                await registration.Invoke(services.GetRequiredService(registration.HandlerType), evt, ct).ConfigureAwait(false);
            }

            await session.CommitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            await session.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
            throw;
        }
    }

    private sealed record Message(long Id, Guid EventId, string EventType, int EventVersion, int? CompanyId, Guid CorrelationId, string Payload, int Attempts);
}
