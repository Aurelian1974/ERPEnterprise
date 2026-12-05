using Erp.Core.Application;
using Erp.Core.Application.Items;
using Erp.Core.Contracts;
using Erp.Core.Infrastructure;
using Erp.Core.Infrastructure.Licensing;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Core.Tests.Sql;

/// <summary>
/// Nomenclatoarele e-Factura ale Nucleului pe SQL Server real (V5.5): sarbatorile legale livrate si cele adaugate (calendarul zilelor lucratoare),
/// unitatile UN/ECE (o UM cu cod necunoscut e refuzata) si codul CPV al articolului.
/// </summary>
[Collection(SqlServerCollection.Name)]
[Trait("Category", "Integration")]
public sealed class EInvoiceNomenclatureIntegrationTests(TradeNomenclatureDatabase database) : IClassFixture<TradeNomenclatureDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ServiceProvider Services()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddErpMediator(typeof(EInvoiceNomenclatureIntegrationTests).Assembly);
        services.AddCoreInfrastructure(database.ConnectionString, new LicenseOptions(Development: true));
        services.AddSingleton<ILicenseInfo>(new FakeLicense());
        var context = new FakeContext { UserId = database.AdminId, CompanyId = database.CompanyId };
        context.Permissions.UnionWith([CorePermissions.ItemView, CorePermissions.ItemManage, CorePermissions.NomenclatureManage]);
        services.AddSingleton<ICurrentContext>(context);
        services.AddSingleton<Erp.Core.Application.Me.ICurrentUserProfile>(context);
        services.AddScoped<HandlerCalls>();
        return services.BuildServiceProvider();
    }

    private async Task<T> Send<T>(IRequest<T> request)
    {
        await using var provider = Services();
        using var scope = provider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(request, Ct);
    }

    private static async Task<string> Error(Func<Task> action) => (await Assert.ThrowsAsync<ErpException>(action)).Code;

    [Fact]
    [Trait("Criteriu", "02.03-V5-A10")]
    public async Task The_holiday_calendar_has_the_legal_days_and_takes_new_ones()
    {
        var y2027 = await Send(new ListPublicHolidays(2027));
        // Pastele ortodox 2027: 2 mai; Rusaliile: 20–21 iunie; plus 1 Decembrie si Craciunul.
        Assert.Contains(y2027, h => h.HolidayDate == new DateOnly(2027, 5, 2));
        Assert.Contains(y2027, h => h.HolidayDate == new DateOnly(2027, 6, 21));
        Assert.Contains(y2027, h => h.HolidayDate == new DateOnly(2027, 12, 1));
        Assert.Contains(y2027, h => h.HolidayDate == new DateOnly(2027, 12, 25));

        var extra = new DateOnly(2031, 1, 1);
        await Send(new SavePublicHoliday(extra, "Anul Nou"));
        await Send(new SavePublicHoliday(extra, "Anul Nou (redenumit)"));
        Assert.Equal("Anul Nou (redenumit)", (await Send(new ListPublicHolidays(2031))).Single(h => h.HolidayDate == extra).Name);

        await using (var provider = Services())
        {
            var calendar = provider.GetRequiredService<IWorkingCalendar>();
            var days = await calendar.GetHolidaysAsync(new DateOnly(2030, 12, 1), new DateOnly(2031, 1, 31), Ct);
            Assert.Contains(extra, days);
            Assert.Contains(new DateOnly(2030, 12, 25), days);
            Assert.DoesNotContain(new DateOnly(2031, 1, 5), days);
        }

        await Send(new DeletePublicHoliday(extra));
        Assert.DoesNotContain(await Send(new ListPublicHolidays(2031)), h => h.HolidayDate == extra);
    }

    [Fact]
    public async Task Units_must_use_an_en16931_code_and_the_common_ones_are_marked()
    {
        var common = await Send(new SearchUneceUnits(null, OnlyCommon: true, Top: 200));
        Assert.Contains(common, u => u.Code == "H87");
        Assert.Contains(common, u => u.Code == "KGM");
        Assert.Contains(await Send(new SearchUneceUnits("XBX")), u => u.Code == "XBX");

        var code = "U" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        Assert.Equal(EInvoiceNomenclatureCodes.UneceUnitInvalid,
            await Error(() => Send(new SaveUnitsOfMeasure([new UnitOfMeasureInput(null, code, "Unitate test", "ZZZ", true, null)]))));
        await Send(new SaveUnitsOfMeasure([new UnitOfMeasureInput(null, code, "Unitate test", "ZP", true, null)]));
    }

    [Fact]
    public async Task An_item_gets_a_valid_cpv_code_found_by_text_or_code()
    {
        var byText = await Send(new SearchCpvCodes("minera"));
        Assert.Contains(byText, c => c.Code == "15981100-9");
        Assert.Single(await Send(new SearchCpvCodes("15981100")));

        var lookups = await Send(new GetItemLookups());
        var code = "CPV" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant();
        var item = await Send(new SaveItem(null, code, "Articol " + code, 1, lookups.UomSets.Single(s => s.Code == "BUC").Id,
            lookups.VatRates.Single(v => v.Code == "S21").Id, null, null, null, true, null, null, null, null, null, true, null));

        await Send(new SetItemCpvCode(item.Id, "15981100-9"));
        var detail = await Send(new GetItem(item.Id));
        Assert.Equal(("15981100-9", true), (detail.CpvCode, detail.CpvName?.Length > 0));

        Assert.Equal(EInvoiceNomenclatureCodes.CpvInvalid, await Error(() => Send(new SetItemCpvCode(item.Id, "99999999-9"))));
        await Send(new SetItemCpvCode(item.Id, null));
        Assert.Null((await Send(new GetItem(item.Id))).CpvCode);
    }
}
