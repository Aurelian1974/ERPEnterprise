using Erp.Finance.Api;
using Erp.Finance.Application.Bank;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.Finance.Tests.Bank;

/// <summary>Cererea de validare a unui ordin de plata ajunge intreaga la comanda, pe un server HTTP de test, fara baza de date.</summary>
public sealed class PaymentOrderEndpointTests
{
    /// <summary>
    /// F3 3.8 (R245): cele doua confirmari sunt separate. Fara „confirmWarnings”, un ordin pe o factura neprimita in SPV sau in litigiu nu s-ar putea valida niciodata
    /// din ecran; lipsa din cerere inseamna neconfirmat.
    /// </summary>
    [Theory]
    [Trait("Criteriu", "02.02-F3-A8")]
    [InlineData("""{"rowVersion":"AQ==","confirmAnafInactive":false,"confirmWarnings":true}""", false, true)]
    [InlineData("""{"rowVersion":"AQ==","confirmAnafInactive":true,"confirmWarnings":false}""", true, false)]
    [InlineData("""{"rowVersion":"AQ=="}""", false, false)]
    public async Task The_confirmations_of_the_request_reach_the_validation_of_the_order(string body, bool anafInactive, bool warnings)
    {
        var sender = new RecordingSender();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<ISender>(sender);
        await using var app = builder.Build();
        app.MapFinanceApi();
        await app.StartAsync(TestContext.Current.CancellationToken);

        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        using var response = await app.GetTestClient().PostAsync(new Uri("/api/finance/payment-orders/7/validate", UriKind.Relative), content, TestContext.Current.CancellationToken);

        response.EnsureSuccessStatusCode();
        var command = Assert.IsType<ValidatePaymentOrder>(sender.Request);
        Assert.Equal((7, anafInactive, warnings), (command.Id, command.ConfirmAnafInactive, command.ConfirmWarnings));
    }

    /// <summary>Retine cererea primita si raspunde cu valoarea implicita a rezultatului.</summary>
    private sealed class RecordingSender : ISender
    {
        public object? Request { get; private set; }

        public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult<TResponse>(default!);
        }

        public Task Send<TRequest>(TRequest request, CancellationToken cancellationToken = default) where TRequest : IRequest => throw new NotSupportedException();

        public Task<object?> Send(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IAsyncEnumerable<TResponse> CreateStream<TResponse>(IStreamRequest<TResponse> request, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IAsyncEnumerable<object?> CreateStream(object request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
