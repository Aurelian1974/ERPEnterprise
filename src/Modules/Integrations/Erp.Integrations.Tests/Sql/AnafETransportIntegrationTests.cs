using System.Net;
using System.Text;
using Erp.Core.Application.Abstractions;
using Erp.Core.Contracts;
using Erp.Integrations.Application.Companies;
using Erp.Integrations.Application.Connections;
using Erp.Integrations.Domain;
using Erp.Integrations.Infrastructure.ETransport;
using Erp.Integrations.Tests.ETransport;
using Erp.Sales.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Erp.Integrations.Tests.Sql;

/// <summary>
/// RO e-Transport (02.14, I6): cererea in tranzactia modulului sursa, fereastra de 3 zile fara apel la ANAF, incarcarea cu UIT-ul, starea si
/// ETransportRaspuns cu valabilitatea; corectia, stergerea si confirmarea cu tipul de mesaj corect.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class AnafETransportIntegrationTests(IntegrationsDatabase database) : IntegrationsTestBase(database), IClassFixture<IntegrationsDatabase>
{
    private const string Callback = "https://erp.exemplu.ro/api/integrations/anaf/callback";

    private static readonly DateOnly Today =
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Bucharest")));

    [Fact]
    [Trait("Criteriu", "02.14-I6-A1")]
    [Trait("Criteriu", "02.14-I6-A2")]
    public async Task The_notification_is_queued_uploaded_and_answered_with_the_uit_and_its_validity()
    {
        await Served();
        Assert.True(await Gateway(g => g.IsEnabledAsync(Database.CompanyId, Ct)));
        Assert.False(await Gateway(g => g.IsEnabledAsync(Database.OtherCompanyId, Ct)));

        // A2: transportul peste 3 zile se inchide pe loc cu 55501, fara apel la ANAF; la fel datele lipsa (55502).
        var late = await Gateway(g => g.SubmitAsync(Declaration(7001, Today.AddDays(4)), Ct));
        var incomplete = await Gateway(g => g.SubmitAsync(Declaration(7002, Today) with { VehicleNo = null }, Ct));
        Assert.Equal((byte)4, await Query<byte>("SELECT Status FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = late }));
        Assert.Contains(ETransportRules.DateWindowCode, await Query<string>("SELECT LastError FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = late }),
            StringComparison.Ordinal);
        Assert.Equal(2, await Responses(late, incomplete));
        Assert.Empty(Anaf.Requests);

        // A1: declaratia buna intra in coada cu XML-ul v2 si valabilitatea calculata (5 zile cu ziua transportului).
        var day = Today.AddDays(1);
        var id = await Gateway(g => g.SubmitAsync(Declaration(7003, day), Ct));
        var row = await Query<RequestRow>("""
            SELECT Kind, Status, Endpoint, UitValidUntil, CAST(CASE WHEN PayloadAttachmentId IS NULL THEN 0 ELSE 1 END AS bit) AS HasPayload
            FROM intg.AnafRequest WHERE RequestId = @Id
            """, new { Id = id });
        Assert.Equal(new RequestRow(3, 1, "ETRANSPORT/ws/v1/upload/ETRANSP/18547290/2", day.AddDays(4).ToDateTime(TimeOnly.MinValue), true), row);

        Anaf.Respond(request => request.RequestUri!.AbsolutePath switch
        {
            "/test/ETRANSPORT/ws/v1/upload/ETRANSP/18547290/2" =>
                Json("""{"dateResponse":"202612081015","ExecutionStatus":0,"index_incarcare":6000701,"UIT":"4L5Y2W6Q0C8K4A05","trace_id":"t-1"}"""),
            "/test/ETRANSPORT/ws/v1/stareMesaj/6000701" => Json("""{"stare":"ok","dateResponse":"202612081017","ExecutionStatus":0,"trace_id":"t-2"}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });

        Assert.Equal(1, await Jobs().SendAsync(Ct));
        var upload = Assert.Single(Anaf.Requests);
        Assert.Contains("<notificare codTipOperatiune=\"30\">", upload.Body, StringComparison.Ordinal);
        Assert.Equal(new UitRow("4L5Y2W6Q0C8K4A05", 2), await Query<UitRow>("SELECT Uit, Status FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = id }));
        Assert.Equal(0, await Responses(id));

        // UIT-ul devine valid dupa stareMesaj ok: ETransportRaspuns cu codul si valabilitatea, o singura data.
        await Execute("UPDATE intg.AnafRequest SET NextAttemptAt = NULL WHERE RequestId = @Id", new { Id = id });
        Assert.Equal(1, await Jobs().StatusAsync(Ct));
        Assert.Equal((byte)3, await Query<byte>("SELECT Status FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = id }));
        var payload = await Query<string>("SELECT Payload FROM core.Outbox WHERE EventType LIKE N'%ETransportRaspuns%' AND Payload LIKE @Id",
            new { Id = $"%{id}%" });
        Assert.Contains("4L5Y2W6Q0C8K4A05", payload, StringComparison.Ordinal);
        Assert.Contains(day.AddDays(4).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), payload, StringComparison.Ordinal);
        Assert.Equal(0, await Jobs().StatusAsync(Ct));
        Assert.Equal(1, await Responses(id));
    }

    [Fact]
    [Trait("Criteriu", "02.14-I6-A3")]
    public async Task Correction_deletion_and_confirmation_send_their_message_type_and_update_the_declaration()
    {
        await Served();
        const string uit = "6T1Q7E3U0R8T4R32";
        var day = Today.AddDays(1);
        var notification = await Gateway(g => g.SubmitAsync(Declaration(7101, day), Ct));
        await Execute("UPDATE intg.AnafRequest SET Status = 3, Uit = @Uit, UploadIndex = 6001001 WHERE RequestId = @Id", new { Id = notification, Uit = uit });

        // UIT-ul necunoscut integrarii (obtinut manual) nu se poate corecta: 55503.
        var unknown = await Assert.ThrowsAsync<ErpException>(() => Gateway(g => g.CorrectAsync("ABCDEFHJKLMNPQ12", new ETransportCorrectionDto("B01XYZ", null, null), Ct)));
        Assert.Equal("INTG_ETRANSPORT_UIT_UNKNOWN", unknown.Code);

        var correction = await Gateway(g => g.CorrectAsync(uit, new ETransportCorrectionDto("CJ 02 XYZ", null, day.AddDays(1)), Ct));
        var deletion = await Gateway(g => g.CancelAsync(uit, "Aviz stornat", Ct));
        var confirmation = await Gateway(g => g.ConfirmArrivalAsync(uit, DateTime.UtcNow, Ct));
        var rows = await QueryList<OperationRow>("""
            SELECT Kind, Uit, UitValidUntil, SourceDocumentType, SourceDocumentId FROM intg.AnafRequest WHERE RequestId IN (@A, @B, @C) ORDER BY Kind
            """, new { A = correction, B = deletion, C = confirmation });
        Assert.Equal([(byte)4, (byte)5, (byte)6], rows.Select(r => r.Kind));
        Assert.All(rows, r => Assert.Equal((uit, "Sales.DeliveryNote", 7101L), (r.Uit, r.SourceDocumentType, r.SourceDocumentId)));
        Assert.Equal(day.AddDays(5).ToDateTime(TimeOnly.MinValue), rows[0].UitValidUntil);

        var index = 6001100;
        Anaf.Respond(request => request.RequestUri!.AbsolutePath switch
        {
            "/test/ETRANSPORT/ws/v1/upload/ETRANSP/18547290/2" => Json($$"""{"ExecutionStatus":0,"index_incarcare":{{Interlocked.Increment(ref index)}}}"""),
            var path when path.StartsWith("/test/ETRANSPORT/ws/v1/stareMesaj/", StringComparison.Ordinal) => Json("""{"stare":"ok","ExecutionStatus":0}"""),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        Assert.Equal(3, await Jobs().SendAsync(Ct));
        var bodies = Anaf.Requests.Select(r => r.Body).ToList();
        Assert.Contains(bodies, b => b!.Contains($"<corectie uit=\"{uit}\" />", StringComparison.Ordinal) && b.Contains("nrVehicul=\"CJ02XYZ\"", StringComparison.Ordinal));
        Assert.Contains(bodies, b => b!.Contains($"<stergere uit=\"{uit}\" />", StringComparison.Ordinal));
        Assert.Contains(bodies, b => b!.Contains($"<confirmare uit=\"{uit}\" tipConfirmare=\"10\" />", StringComparison.Ordinal));

        await Execute("UPDATE intg.AnafRequest SET NextAttemptAt = NULL WHERE Status = 2");
        Assert.Equal(3, await Jobs().StatusAsync(Ct));
        Assert.Equal(3, await Query<int>("SELECT COUNT(*) FROM intg.AnafRequest WHERE RequestId IN (@A, @B, @C) AND Status = 3",
            new { A = correction, B = deletion, C = confirmation }));
        Assert.Equal(3, await Responses(correction, deletion, confirmation));

        // Corectia prelucrata e declaratia in vigoare: urmatoarea corectie porneste de la ea.
        var second = await Gateway(g => g.CorrectAsync(uit, new ETransportCorrectionDto(null, "CJ03REM", null), Ct));
        Assert.Equal(day.AddDays(5).ToDateTime(TimeOnly.MinValue),
            await Query<DateTime>("SELECT UitValidUntil FROM intg.AnafRequest WHERE RequestId = @Id", new { Id = second }));
    }

    /// <summary>Firma curenta deservita de o conexiune autorizata, cu e-Transport pornit; cererile ramase din testul anterior se inchid.</summary>
    private async Task Served()
    {
        await Execute("UPDATE intg.AnafRequest SET Status = 6, NextAttemptAt = NULL WHERE Status IN (1, 2, 5)");
        if (await Query<int>("SELECT COUNT(*) FROM intg.AnafCompany WHERE CompanyId = @Id", new { Id = Database.CompanyId }) > 0)
        {
            Anaf.Requests.Clear();
            return;
        }

        var connection = await Send(new SaveAnafConnection(null, "e-Transport " + Guid.NewGuid().ToString("N")[..6], AnafEnvironment.Test, "client-etr", "SECRET",
            Callback, null));
        var authorize = new Uri((await Send(new StartAnafAuthorization(connection.Id))).AuthorizeUrl);
        var state = Uri.UnescapeDataString(authorize.Query.TrimStart('?').Split('&').Single(p => p.StartsWith("state=", StringComparison.Ordinal))[6..]);
        Anaf.RespondJson("""{"access_token":"ACCESS-ETR","refresh_token":"REFRESH-ETR","expires_in":7776000}""");
        await Send(new CompleteAnafAuthorization("CODE", state));
        await Send(new SaveAnafCompany(connection.Id, false, false, true, null));
        Anaf.Requests.Clear();
    }

    /// <summary>O operatie a portului in tranzactia „modulului sursa”, confirmata.</summary>
    private async Task<T> Gateway<T>(Func<IETransportGateway, Task<T>> work)
    {
        await using var provider = Services(null, null);
        using var scope = provider.CreateScope();
        var unit = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        await unit.BeginAsync(Ct);
        try
        {
            var result = await work(scope.ServiceProvider.GetRequiredService<IETransportGateway>());
            await unit.CommitAsync(Ct);
            return result;
        }
        catch
        {
            await unit.RollbackAsync(Ct);
            throw;
        }
    }

    private AnafETransportJobs Jobs()
    {
        var provider = WorkerServices();
        return new AnafETransportJobs(provider.GetRequiredService<IServiceScopeFactory>(), TimeProvider.System, NullLogger<AnafETransportJobs>.Instance);
    }

    private Task<int> Responses(params Guid[] requests) =>
        Query<int>($"SELECT COUNT(*) FROM core.Outbox WHERE EventType LIKE N'%ETransportRaspuns%' AND ({string.Join(" OR ", requests.Select(r => $"Payload LIKE N'%{r}%'"))})");

    private ETransportDeclarationDto Declaration(long noteId, DateOnly day) =>
        ETransportXmlTests.Declaration(day) with { CompanyId = Database.CompanyId, SourceDocumentId = noteId, DocumentNumber = $"AV-{noteId}" };

    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed record UitRow(string Uit, byte Status);

    private sealed record OperationRow(byte Kind, string Uit, DateTime? UitValidUntil, string SourceDocumentType, long SourceDocumentId);

    private sealed record RequestRow(byte Kind, byte Status, string Endpoint, DateTime? UitValidUntil, bool HasPayload);
}
