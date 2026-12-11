using System.Text;
using Erp.FixedAssets.Application.InUse;

namespace Erp.FixedAssets.Tests;

/// <summary>Fisierul preluarii initiale a obiectelor in folosinta (02.15 M6 3.1; pasul M6.4): antetul, separatorul, sumele si erorile pe rand.</summary>
public sealed class InUseOpeningImportTests
{
    private static InUseOpeningParse Parse(string text) => InUseOpeningImport.Parse(Encoding.UTF8.GetBytes(text));

    [Fact]
    [Trait("Criteriu", "02.15-M6-3.1")]
    public void The_file_skips_the_header_reads_romanian_and_point_amounts_and_quoted_cells()
    {
        var parsed = Parse("﻿" + InUseOpeningImport.Header + "\r\nMON-24;M012;CJ-B1;CC-1;3;\"1.240,00\";\"Birou; etaj 2\"\r\n\r\nSC-ERG;;CJ-B1;;2;450.5;\r\n");
        Assert.Empty(parsed.Errors);
        Assert.Equal(2, parsed.Rows.Count);
        Assert.Equal(new InUseOpeningRow(2, "MON-24", "M012", "CJ-B1", "CC-1", 3m, 1_240m, "Birou; etaj 2"), parsed.Rows[0]);
        Assert.Equal((4, (string?)null, 450.5m, (string?)null), (parsed.Rows[1].RowNumber, parsed.Rows[1].EmployeeNo, parsed.Rows[1].UnitValue, parsed.Rows[1].Notes));
    }

    [Fact]
    [Trait("Criteriu", "02.15-M6-3.1")]
    public void Each_wrong_row_is_reported_with_its_number()
    {
        var parsed = Parse("CodArticol,Marca,Locatie,CentruCost,Cantitate,ValoareUnitara\n,M1,,,1,1\nA,,,,1,1\nB,M1,,,0,1\nC,M1,,,1,-1\nD,M1,,,1,1.1234567\nE,M1,,,1,10\n");
        Assert.Equal(["Rândul 2", "Rândul 3", "Rândul 4", "Rândul 5", "Rândul 6"], parsed.Errors.Select(e => e[..8]));
        Assert.Equal("E", Assert.Single(parsed.Rows).ItemCode);
    }
}
