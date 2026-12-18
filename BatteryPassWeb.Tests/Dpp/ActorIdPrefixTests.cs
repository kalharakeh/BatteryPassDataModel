using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Values;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package E4 (W11, second half, decision 138): the editors show the fixed start of #7 and #12 as text, so the team types
/// only the nine digits. The stored and published value stays the whole string, byte for byte as before.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class ActorIdPrefixTests(MongoFixture mongo)
{
    private const string Full = "iso6523-actorid-upis::0060:778474481";

    private static AttributeForm Form(int number) => AttributeFormsTests.Forms.For(AttributeCatalog.ByNumber(number));

    private static string FieldOf(int number) => Form(number).FieldName(Form(number).Inputs[0]);

    private static Func<string, string?> Posting(int number, string typed, bool withPrefix) => name =>
        name == FieldOf(number) ? typed : name == IdentifierForms.ActorIdPrefixField(FieldOf(number)) && withPrefix ? IdentifierForms.ActorIdPrefix : null;

    private async Task<EditorPost> ReadAsync(int number, string typed, bool withPrefix)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var editor = PageTesting.Editor(rig);
        return editor.Read([AttributeCatalog.ByNumber(number)], new Dictionary<string, AttributeValue>(StringComparer.Ordinal), Posting(number, typed, withPrefix));
    }

    [Theory]
    [InlineData(7)]
    [InlineData(12)]
    public async Task TheWholeStringTyped_ShouldBeSavedExactlyAsBefore(int number)
    {
        var property = AttributeCatalog.ByNumber(number).Property;

        var before = await ReadAsync(number, Full, withPrefix: false); // an old page, a script, the workbook: no prefix field
        var after = await ReadAsync(number, Full, withPrefix: true);   // the new page, whole string pasted into the number box

        Assert.Equal(Full, before.Changed[property].GetValue<string>());
        Assert.Equal(before.Changed[property].ToJsonString(), after.Changed[property].ToJsonString());
    }

    [Theory]
    [InlineData(7, "778474481")]
    [InlineData(12, " 778474481 ")]
    public async Task TheNumberTyped_ShouldBeJoinedToTheFixedStart(int number, string typed)
    {
        var post = await ReadAsync(number, typed, withPrefix: true);

        Assert.Equal(Full, post.Changed[AttributeCatalog.ByNumber(number).Property].GetValue<string>());
        Assert.Equal(Full, post.Texts[FieldOf(number)]); // what the page shows again after a refusal, and what the stamp compares
    }

    [Fact]
    public async Task ANumberTypedWithoutTheFixedStartPosted_ShouldBeKeptAsItIs()
    {
        var post = await ReadAsync(7, "778474481", withPrefix: false); // another form for another company: kept as typed (the note says so)

        Assert.Equal("778474481", post.Changed[AttributeCatalog.ByNumber(7).Property].GetValue<string>());
    }

    [Fact]
    public async Task AWrongNumberTyped_ShouldStillBeKeptWithTheNote_NotRefused()
    {
        var post = await ReadAsync(7, "12345", withPrefix: true);

        var saved = post.Changed[AttributeCatalog.ByNumber(7).Property].GetValue<string>();
        Assert.Equal(IdentifierForms.ActorIdPrefix + "12345", saved);
        Assert.NotNull(IdentifierForms.ActorIdNote(7, saved)); // "Not in the usual form ... It is kept as it is."
    }

    [Fact]
    public async Task AnotherFormPastedIntoTheNumberBox_ShouldNotGetTheFixedStartInFront()
    {
        const string other = "iso6523-actorid-upis::0088:5790000436149";

        var post = await ReadAsync(12, other, withPrefix: true);

        Assert.Equal(other, post.Changed[AttributeCatalog.ByNumber(12).Property].GetValue<string>());
    }

    [Fact]
    public async Task ABlankNumber_ShouldBeNoValue_AsABlankWholeStringIs()
    {
        var blank = await ReadAsync(7, "  ", withPrefix: true);

        Assert.Empty(blank.Changed);
        Assert.Equal(string.Empty, blank.Texts[FieldOf(7)].Trim());
    }

    [Fact]
    public async Task AnUnchangedStoredValue_ShouldNotBeAChange_WhenThePageSendsItsNumberBack()
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var editor = PageTesting.Editor(rig);
        var attribute = AttributeCatalog.ByNumber(7);
        var stored = new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
        {
            [attribute.Property] = new() { Value = JsonValue.Create(Full), GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "form" },
        };

        var post = editor.Read([attribute], stored, Posting(7, "778474481", withPrefix: true), editor.Stamp([attribute], stored, null));

        Assert.Empty(post.Changed);
        Assert.Empty(post.Removals);
        Assert.Empty(post.Conflicts);
    }

    [Theory]
    [InlineData(Full, "778474481")]
    [InlineData("", "")]
    public void AValueThatPutsBackTogetherExactly_ShouldShowSplit(string stored, string number) =>
        Assert.Equal(number, IdentifierForms.ActorIdNumber(stored));

    [Theory]
    [InlineData("iso6523-actorid-upis::0060:")] // the bare start: an empty box would remove it
    [InlineData("iso6523-actorid-upis::0060: 778474481")] // a space after the start
    [InlineData("iso6523-actorid-upis::0060:778474481 ")] // a space at the end
    [InlineData("iso6523-actorid-upis::0060:778::474481")] // a second "::"
    [InlineData("iso6523-actorid-upis::0060:::")]
    [InlineData("  ")]
    [InlineData("778474481")]
    [InlineData("iso6523-actorid-upis::0088:5790000436149")]
    [InlineData("ISO6523-actorid-upis::0060:778474481")]
    public void AnyOtherValue_ShouldShowWhole_WithoutTheFixedStart(string stored) =>
        Assert.Null(IdentifierForms.ActorIdNumber(stored));

    [Theory]
    [InlineData("0088:5790000436149")] // another scheme typed into a blank box: not given the DUNS start
    [InlineData("iso6523-actorid-upis::0088:5790000436149")]
    [InlineData(Full)]
    public void ATextWithAColon_ShouldBeKeptAsTyped_NotGivenTheFixedStart(string typed) =>
        Assert.Equal(typed, IdentifierForms.JoinActorId(typed, IdentifierForms.ActorIdPrefix));

    [Theory]
    [InlineData("778474481")]
    [InlineData(" 778474481 ")]
    [InlineData("abc")]
    public void ATextWithoutAColon_ShouldGetTheFixedStart(string typed) =>
        Assert.Equal(IdentifierForms.ActorIdPrefix + typed.Trim(), IdentifierForms.JoinActorId(typed, IdentifierForms.ActorIdPrefix));

    [Theory]
    [InlineData("iso6523-actorid-upis::0060:")]
    [InlineData("iso6523-actorid-upis::0060: 778474481")]
    [InlineData("iso6523-actorid-upis::0060:778::474481")]
    [InlineData("iso6523-actorid-upis::0060:778474481 ")]
    [InlineData(Full)]
    [InlineData("778474481")]
    public async Task SavingThePageUntouched_ShouldNeverChangeAStoredValue(string stored)
    {
        var rig = await PublicationTesting.RigAsync(mongo);
        var editor = PageTesting.Editor(rig);
        var attribute = AttributeCatalog.ByNumber(7);
        var values = new Dictionary<string, AttributeValue>(StringComparer.Ordinal)
        {
            [attribute.Property] = new() { Value = JsonValue.Create(stored), GeneratedAtUtc = DppTestSeed.GeneratedAtUtc, Source = "form" },
        };

        // What the page posts: the number and the marker where it showed the fixed start, the whole value where it didn't.
        var shown = IdentifierForms.ActorIdNumber(stored);
        var name = FieldOf(7);
        var post = editor.Read([attribute], values, n => n == name ? shown ?? stored : n == IdentifierForms.ActorIdPrefixField(name) && shown is not null ? IdentifierForms.ActorIdPrefix : null, editor.Stamp([attribute], values, null));

        Assert.Empty(post.Changed);
        Assert.Empty(post.Removals);
        Assert.Empty(post.Conflicts);
        Assert.Equal(stored, post.Texts[name]); // and the text the page would show again is the stored one
    }
}
