using System.Globalization;
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Schemas;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// The manufacturing date (#17) is a month from 2015-01 to this month wherever it is typed or sent, as a correction's
/// (package MD) and the battery system export's (landing A, 7 Dec 2026: a draft took 2099-01 and 2014-12).
/// </summary>
public sealed class ManufacturingDateRangeTests
{
    private static readonly OfficialSchemas Schemas = OfficialSchemas.Load();

    private static IReadOnlyList<SchemaIssue> Check(string month) =>
        new AttributeValueValidator(Schemas).Validate(AttributeCatalog.ByNumber(17), JsonValue.Create(month));

    [Fact]
    public void AMonthFrom2015ToThisMonth_ShouldPass()
    {
        Assert.Empty(Check("2015-01"));
        Assert.Empty(Check("2026-08"));
        Assert.Empty(Check(DateTime.UtcNow.ToString("yyyy-MM", CultureInfo.InvariantCulture)));
    }

    [Theory]
    [InlineData("2099-01")]
    [InlineData("2014-12")]
    public void AMonthOutsideTheRange_ShouldBeRefused(string month)
    {
        var issue = Assert.Single(Check(month));
        Assert.StartsWith("range: must be a month from 2015-01 to ", issue.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NextMonth_ShouldBeRefused()
    {
        var next = DateTime.UtcNow.AddMonths(1).ToString("yyyy-MM", CultureInfo.InvariantCulture);
        Assert.Single(Check(next));
    }

    [Fact]
    public void AWrongForm_ShouldKeepItsOwnMessage()
    {
        var issues = Check("2026-13");
        Assert.NotEmpty(issues);
        Assert.All(issues, issue => Assert.DoesNotContain("range:", issue.Message, StringComparison.Ordinal));
    }
}
