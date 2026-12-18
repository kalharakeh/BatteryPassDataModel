namespace BatteryPassWeb.Tests.Look;

/// <summary>
/// E4 (manager's last item): on the team's battery list the hidden "Actions" label in the table header is positioned
/// absolutely, and the scroll box around the table was not its reference box, so the label sat outside the box's clip
/// and made the whole page scroll sideways (1057 px at 768 to 900 px). From 768 to 1100 px the scroll box is now the
/// reference box; from 1101 px up nothing changes, and below 768 px the phone rules already do the same.
/// </summary>
public sealed class BatteryListNarrowWindowTests
{
    [Fact]
    public void TheListsScrollBox_ShouldHoldItsAbsoluteChildren_Between768And1100Px_AndOnlyThere()
    {
        var css = ContrastRatio.Css("bp-lists.css");
        var rule = "@media (min-width: 768px) and (max-width: 1100.98px) {\n  .bp-table-scroll:has(.bp-phone-rows) { position: relative; }\n}";

        Assert.Contains(rule, css, StringComparison.Ordinal);
        // Nothing at 1101 px and above: no other rule in the file sets the scroll box's position outside the narrow range.
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(css, @"\.bp-table-scroll:has\(\.bp-phone-rows\)").Count);
    }
}
