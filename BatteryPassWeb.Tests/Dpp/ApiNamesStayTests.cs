using System.Text.Json;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// E2 review, item 3: decision 140 renamed thirteen page labels, but the external API's <c>name</c> field is an
/// integration contract and keeps the names it always gave (the V3 file's own wording, and E5's and E10's).
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ApiNamesStayTests(MongoFixture mongo)
{
    [Theory]
    [InlineData(14, "Economic operator information")]
    [InlineData(19, "Warranty period of the battery")]
    [InlineData(21, "Battery mass")]
    [InlineData(43, "Materials used in cathode, anode and electrolyte")]
    [InlineData(44, "Hazardous substances and their impact")]
    [InlineData(45, "Dismantling information: Manuals for the removal and the disassembly of the battery pack")]
    [InlineData(79, "Internal resistance increase of pack (cell and module recommended)")]
    [InlineData(85, "C-rate of relevant cycle-life test")]
    [InlineData(88, "Temperature range idle state, lower boundary")]
    [InlineData(89, "Temperature range idle state, upper boundary")]
    [InlineData(92, "Information on accidents")]
    [InlineData(1005, "Manufacturing city")]
    [InlineData(1010, "Test of the idle temperature range")]
    public void TheApiName_ShouldStayAsItWas_WhereThePageNameChanged(int number, string name)
    {
        Assert.Equal(name, AttributeCatalog.ApiName(AttributeCatalog.ByNumber(number)));
        Assert.NotEqual(name, AttributeCatalog.ByNumber(number).Name); // the page reads the Commission's wording
    }

    [Fact]
    public void TheApiName_ShouldBeThePageName_ForEveryOtherAttribute()
    {
        Assert.All(
            AttributeCatalog.All.Where(attribute => !AttributeCatalog.ApiNames.ContainsKey(attribute.Number)),
            attribute => Assert.Equal(attribute.Name, AttributeCatalog.ApiName(attribute)));
        Assert.Equal(13, AttributeCatalog.ApiNames.Count);
    }

    [Fact]
    public async Task ThePathsAndValues_ShouldGiveTheOldNames()
    {
        var rig = await PublicationTesting.PublishedRigAsync(mongo).WithClustersAsync();
        var token = (await DppApiControllerTests.Repository(rig).CreateTokenAsync("global", ExternalTokenAccessMode.Read, [], false, true, "test")).PlainToken;
        var id = PassportPagesTests.Identifier(rig);

        var paths = Data(await DppApiControllerTests.Controller(rig, token).Paths(id, null, CancellationToken.None))
            .GetProperty("attributes").EnumerateArray()
            .ToDictionary(attribute => attribute.GetProperty("key").GetString()!, attribute => attribute.GetProperty("name").GetString());
        Assert.Equal("Battery mass", paths["batteryMass"]);
        Assert.Equal("Hazardous substances and their impact", paths["hazardousSubstancesAndTheirImpact"]);
        Assert.Equal("Battery serial number", paths["batterySerialNumber"]);

        var mass = AttributeCatalog.ByNumber(21);
        var values = Data(await DppApiControllerTests.Controller(rig, token).Values(id, [mass.Path], CancellationToken.None))
            .GetProperty("values").EnumerateArray().Single();
        Assert.Equal("Battery mass", values.GetProperty("name").GetString());
    }

    private static JsonElement Data(IActionResult result)
    {
        var answer = Assert.IsType<ObjectResult>(result);
        Assert.Equal(StatusCodes.Status200OK, answer.StatusCode);
        return DppApiControllerTests.Json(answer).GetProperty("data");
    }
}
