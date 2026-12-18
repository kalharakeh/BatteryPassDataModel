using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.EuView;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Demo;

/// <summary>
/// Item 4 of package R2: after "Reset demo data", the EU view of every published demo passport passes the EU's schemas:
/// the public view as anyone reads it, and all four views as the EU registry reads them with its token.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class EuViewDemoTests(MongoFixture mongo)
{
    [Fact]
    public async Task EveryDemoPassport_ShouldGiveEuViewsThatPassTheEusSchemas()
    {
        using var rig = await DemoRig.StartAsync(mongo, dunsIds: true);
        await rig.Demo.ResetAsync(DemoRig.Who);
        var api = rig.Services.GetRequiredService<PassportApi>();
        var rows = (await rig.Services.GetRequiredService<BatteryPages>().ListAsync(null)).Rows.Where(row => row.Latest is not null).ToArray();
        var schemas = EuSchemas.Load();

        Assert.NotEmpty(rows);
        var checkedViews = 0;
        foreach (var row in rows)
        {
            var anonymous = (await api.ReadAsync(Reader.Anonymous, row.Identifier))!;
            var registry = (await api.ReadAsync(DppReaders.EuRegistry("ORG-TEST"), row.Identifier))!;
            var answers = anonymous.Sources.Model.Answers();

            var pub = EuViewMapper.Map(anonymous.Passport, answers);
            Assert.True(schemas.Check(EuViewName.Pub, pub.Pub).Count == 0, $"{row.Identifier}: {string.Join("; ", pub.Missing.Select(gap => $"{gap.Field.Name}: {gap.Why}"))}");
            Assert.Empty(schemas.Undeclared(EuViewName.Pub, pub.Pub));

            var full = EuViewMapper.Map(registry.Passport, answers);
            foreach (var view in Enum.GetValues<EuViewName>())
            {
                Assert.True(schemas.Check(view, full.View(view)).Count == 0, $"{row.Identifier} {view}: {string.Join("; ", full.Missing.Select(gap => $"{gap.Field.Name}: {gap.Why}"))}");
                checkedViews++;
            }

            Assert.Empty(schemas.CheckAll(full.Combined()));
            Assert.Empty(schemas.UndeclaredInAny(full.Combined()));
            Assert.Empty(full.Missing);
            Assert.Equal(pub.Pub.ToJsonString(), Public(full).ToJsonString());
        }

        Assert.Equal(rows.Length * 4, checkedViews);
    }

    /// <summary>The public view is the same whoever reads it: the registry's copy, less the restricted views.</summary>
    private static System.Text.Json.Nodes.JsonObject Public(EuDocument document) => document.Pub;
}
