using System.Collections.Concurrent;
using Erp.Core.Contracts;

namespace Erp.Integrations.Tests;

/// <summary>Contextul cererii in teste: utilizatorul, firma curenta si permisiunile.</summary>
public sealed class FakeContext : ICurrentContext
{
    public bool IsAuthenticated { get; set; } = true;

    public int UserId { get; set; } = 1;

    public int CompanyId { get; set; } = 1;

    public Guid CorrelationId { get; set; } = Guid.NewGuid();

    public string? IdempotencyKey { get; set; }

    public string? IpAddress { get; set; } = "127.0.0.1";

    public HashSet<string> Permissions { get; } = new(StringComparer.Ordinal);

    public bool HasPermission(string permission, DimensionRef? scope = null) => IsAuthenticated && Permissions.Contains(permission);
}

/// <summary>Licenta in teste: Nucleul si Integrarile active.</summary>
public sealed class FakeLicense : ILicenseInfo
{
    public HashSet<string> Modules { get; } = new(StringComparer.Ordinal) { "Core", "Integrations" };

    public bool HasLicense => true;

    public bool IsModuleActive(string moduleCode) => Modules.Contains(moduleCode);

    public IReadOnlyCollection<string> ActiveModules => Modules;

    public bool IsFiscalCodeLicensed(string fiscalCode) => true;

    public bool IsCompanyLicensed(int companyId) => true;

    public int? GetLimit(string limitCode) => null;

    public DateOnly? ValidUntil => new(2099, 12, 31);

    public DateOnly? UpdatesUntil => null;

    public bool ClockBehind => false;

    public string? CustomerName => "Grupul Exemplu";

    public LicenseState State => LicenseState.Valid;
}

/// <summary>Cererea primita de serverul ANAF de test: metoda, adresa, autorizarea si corpul.</summary>
public sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? Authorization, string? Body);

/// <summary>
/// Handler-ul HTTP de test in locul ANAF (02.14, 12): raspunsurile se dau in ordine (ultimul se repeta), iar cererile se pastreaza pentru verificari.
/// </summary>
public sealed class StubAnafHandler : HttpMessageHandler
{
    private readonly ConcurrentQueue<Func<HttpRequestMessage, HttpResponseMessage>> responses = new();
    private Func<HttpRequestMessage, HttpResponseMessage>? last;

    public ConcurrentQueue<RecordedRequest> Requests { get; } = new();

    public StubAnafHandler Respond(Func<HttpRequestMessage, HttpResponseMessage> response)
    {
        responses.Enqueue(response);
        return this;
    }

    public StubAnafHandler RespondJson(string json, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) =>
        Respond(_ => new HttpResponseMessage(status) { Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json") });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Enqueue(new RecordedRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body));
        if (responses.TryDequeue(out var next))
        {
            last = next;
        }

        return (last ?? throw new InvalidOperationException("Serverul ANAF de test nu are niciun răspuns pregătit."))(request);
    }
}
