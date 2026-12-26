using System.Reflection;
using Erp.Core.Contracts;
using Erp.Sales.Application;
using Erp.Sales.Application.DeliveryOrders;
using Erp.Sales.Contracts;

namespace Erp.Sales.Tests;

/// <summary>
/// Pregatirea dispozitiei scrie numai peste versiunea citita (52017): versiunea cererii ajunge la store si cand handler-ul a citit inaintea altui utilizator.
/// Refuzul procedurilor e probat in DeliveryLogisticsIntegrationTests.
/// </summary>
public sealed class DeliveryOrderPickTests
{
    private static readonly byte[] Version = [0, 0, 0, 0, 0, 0, 0, 7];

    private static readonly DeliveryPickLineInput Line = new(11, [new DeliveryPickInput(9, null, null, null, 5m, null)], null);

    [Fact]
    [Trait("Criteriu", "02.03-V4-A14")]
    public void A_pick_without_the_version_it_started_from_is_a_field_error()
    {
        var validator = new RecordDeliveryOrderPickValidator();

        Assert.True(validator.Validate(new RecordDeliveryOrderPick(4, [Line], Version)).IsValid);
        // Campul lipsa din JSON ajunge null, desi tipul nu il admite.
        foreach (var missing in new[] { null!, Array.Empty<byte>() })
        {
            var error = Assert.Single(validator.Validate(new RecordDeliveryOrderPick(4, [Line], missing)).Errors);
            Assert.Equal((nameof(RecordDeliveryOrderPick.RowVersion), "Lipsește versiunea înregistrării."), (error.PropertyName, error.ErrorMessage));
        }
    }

    [Fact]
    [Trait("Criteriu", "02.03-V4-A14")]
    public async Task Recording_the_quantities_writes_over_the_version_it_started_from()
    {
        var (store, probe) = StoreProbe.For(Order(qtyPicked: 5m));

        await Assert.ThrowsAsync<ReachedStore>(() => new RecordDeliveryOrderPickHandler(store, null!, new FakeContext(), null!)
            .Handle(new RecordDeliveryOrderPick(4, [Line], Version), TestContext.Current.CancellationToken));

        Assert.Equal((nameof(IDeliveryOrderStore.WritePicksAsync), Version), (probe.Method, probe.RowVersion));
    }

    /// <summary>Fara alegeri neinregistrate, incheierea nu mai scrie alegeri, deci versiunea se verifica la schimbarea starii.</summary>
    [Theory]
    [InlineData(null, nameof(IDeliveryOrderStore.WritePicksAsync))]
    [InlineData(5, nameof(IDeliveryOrderStore.SetStatusAsync))]
    [Trait("Criteriu", "02.03-V4-A14")]
    public async Task Completing_starts_from_the_version_it_read(int? qtyPicked, string firstWrite)
    {
        var (store, probe) = StoreProbe.For(Order(qtyPicked));

        await Assert.ThrowsAsync<ReachedStore>(() =>
            new CompleteDeliveryOrderPickingHandler(store, null!, null!, null!, null!, null!, new FakeContext(), null!, TimeProvider.System)
                .Handle(new CompleteDeliveryOrderPicking(4, Version), TestContext.Current.CancellationToken));

        Assert.Equal((firstWrite, Version), (probe.Method, probe.RowVersion));
    }

    private static DeliveryOrderDetail Order(decimal? qtyPicked) => new(
        new DeliveryOrderHeaderDto(4, "DL-4", new DateOnly(2026, 12, 1), 1, "DL-CV", 1, null, new DateOnly(2026, 12, 2), null, null, null, null, 5,
            DeliveryOrderStatus.Picking, null, null, 0m, null, null, false, false, null, null, default, 1, "Test", Version),
        [new DeliveryOrderLineDto(11, 1, 21, 31, null, 1, "Client", null, 41, "V1", "Varianta", true, "buc", 5m, qtyPicked ?? 0m, null, null, 0m, 0m, 0m)],
        [new DeliveryOrderPickDto(51, 11, 9, null, null, null, 5m, qtyPicked, null, null, null, 0m)]);

    private sealed class ReachedStore : Exception;

    /// <summary>Store care da dispozitia si se opreste la prima scriere, retinand versiunea primita de ea.</summary>
    public class StoreProbe : DispatchProxy
    {
        private DeliveryOrderDetail? _order;

        public string? Method { get; private set; }

        public byte[]? RowVersion { get; private set; }

        public static (IDeliveryOrderStore Store, StoreProbe Probe) For(DeliveryOrderDetail order)
        {
            var store = Create<IDeliveryOrderStore, StoreProbe>();
            var probe = (StoreProbe)(object)store;
            probe._order = order;
            return (store, probe);
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            ArgumentNullException.ThrowIfNull(targetMethod);
            if (targetMethod.Name == nameof(IDeliveryOrderStore.GetAsync))
            {
                return Task.FromResult(_order);
            }

            Method = targetMethod.Name;
            RowVersion = args?.OfType<byte[]>().SingleOrDefault();
            throw new ReachedStore();
        }
    }
}
