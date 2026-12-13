using Erp.FixedAssets.Application.Counts;

namespace Erp.FixedAssets.Tests;

/// <summary>Eticheta locatiei pentru pagina de scanare (plan 5.1, E20; 02.15 M7.2): codul locatiei e codul de bare, apoi denumirea si firma.</summary>
public sealed class LocationLabelTextTests
{
    [Fact]
    [Trait("Criteriu", "02.15-M7-3.2")]
    public void The_location_code_is_the_barcode_and_the_name_and_company_are_the_text()
    {
        var label = LocationLabelText.Content(new AssetCountRefDto(7, "CLJ-DEP", "Depozit Cluj"), "Firma Demo SRL");

        Assert.Equal("CLJ-DEP", label.InventoryNumber);
        Assert.Equal(["Depozit Cluj", "Firma Demo SRL"], label.Lines);
    }

    [Fact]
    [Trait("Criteriu", "02.15-M7-3.2")]
    public void An_empty_company_name_is_left_out()
    {
        Assert.Equal(["Sediu"], LocationLabelText.Content(new AssetCountRefDto(1, "SED", "Sediu"), " ").Lines);
    }
}
