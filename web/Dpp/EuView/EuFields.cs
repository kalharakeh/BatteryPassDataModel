// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Text.Json.Nodes;
using BatteryPassWeb.Dpp.Catalog;
using static BatteryPassWeb.Dpp.EuView.EuViewMapper;

namespace BatteryPassWeb.Dpp.EuView;

/// <summary>
/// One field of the EU view: its EU name, its view (null for the release addresses every view carries), whether the EU's
/// schema requires it, the app's attributes it comes from (catalogue numbers), its name in the app's words, and how it is
/// made from them.
/// </summary>
public sealed record EuField(string Name, EuViewName? View, bool Required, IReadOnlyList<int> Sources, string Words, Func<EuSource, JsonNode?> Map);

/// <summary>
/// The EU view's fields (decision 94, package R2): every field the EU's IND schemas name that the app fills, in the EU's
/// order, with where its value comes from. One table: the mapper, the battery page's "what the EU view lacks" and the
/// report's table all come from it. Fields the app has no value for (the SBESS values, the discharge C-rate) aren't
/// listed, so they are never sent. The histograms come from the battery system's export (package HI).
/// </summary>
public static class EuFields
{
    // (Battery Pass; K. Al-Harakeh)
    public const string ContentSpecificationIds = "contentSpecificationIds";

    private const int City = 1005, Region = 1006, Country = 1007, BatchLabel = 1008, Symbols = 1009, IdleTest = 1010, TemperatureHistogram = 1021, ChargeHistogram = 1022, ChargingCycles = 1023, DischargingCycles = 1024;

    private static readonly EuViewName Pub = EuViewName.Pub, Res1 = EuViewName.Res1, Res2 = EuViewName.Res2, Res3 = EuViewName.Res3;

    public static IReadOnlyList<EuField> All { get; } =
    [
        // Core (core.schema.json), in the public view; the release addresses in every view.
        new("digitalProductPassportId", Pub, true, [5], "Passport ID", s => Text(s.Value(5)) is { } id ? JsonValue.Create(id) : null),
        new("uniqueProductIdentifier", Pub, true, [6], "Battery ID", s => Text(s.Value(6)) is { } id ? JsonValue.Create(id) : null),
        new("granularity", Pub, true, [3], "Granularity", s => Code(s, 3, Text(s.Value(3), "dppGranularityValue"), new Dictionary<string, string> { [EuFormat.Granularity] = EuFormat.Granularity }, EuFormat.GranularityBase)),
        new("dppStatus", Pub, true, [2], "Passport status", s => Code(s, 2, Text(s.Value(2), "dppStatusValue"), EuFormat.DppStatuses, EuFormat.InstanceStatusBase)),
        new("lastUpdate", Pub, true, [4], "Last update", s => Text(s.Value(4)) is { } when ? JsonValue.Create(when) : null),
        new(ContentSpecificationIds, null, true, [], "Format version", _ => new JsonArray(EuFormat.ContentSpecificationIds.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray())),

        // Public view (pub-batteries.schema.json).
        new("registrantIdentity", Pub, true, [14], "Who registers / is responsible for the passport (economic operator)", s => Text(s.Value(14), "name") is { } name ? JsonValue.Create(name) : null),
        new("manufacturerIdentification", Pub, true, [15], "Manufacturer's name", ManufacturerIdentification),
        new("manufacturerPostalAddress", Pub, true, [15], "Manufacturer's postal address", s => Text(s.Value(15), "postalAddress") is { } address ? JsonValue.Create(address) : null),
        new("manufacturerContactDetails", Pub, false, [15], "Manufacturer's web and e-mail address", ManufacturerContact),
        new("batteryCategory", Pub, true, [20], "Battery category", s => Code(s, 20, Text(s.Value(20), "batteryCategoryValue"), EuFormat.Categories, EuFormat.CategoryBase)),
        new("batteryIdentification", Pub, true, [10, BatchLabel, 11], "Battery identification", BatteryIdentification),
        new("manufacturingPlace", Pub, true, [City, Region, Country], "Manufacturing place", ManufacturingPlace),
        new("manufacturingDate", Pub, true, [17], "Manufacturing date", ManufacturingDate),
        new("batteryWeight", Pub, true, [21], "Battery weight", s => Measured(s, 21, "gramKilogramValue", "gramKilogramUnit")),
        new("batteryCapacity", Pub, true, [57], "Battery capacity", s => Measured(s, 57, "amperehourMiliamperehourValue", "ampereHourMiliamperehourUnit")),
        new("batteryChemistry", Pub, true, [41], "Battery chemistry", Chemistry),
        new("hazardousSubstances", Pub, true, [44], "Hazardous substances (other than mercury, cadmium or lead)", HazardousSubstances),
        new("extinguishingAgent", Pub, true, [26], "Extinguishing agent", ExtinguishingAgent),
        new("criticalRawMaterials", Pub, true, [42], "Critical raw materials", CriticalRawMaterials),
        new("renewableContentShare", Pub, true, [53], "Renewable content share", s => Fixed(s, 53, "percentageValue", "percent")),
        new("minimalVoltage", Pub, true, [64], "Minimum voltage", s => Voltage(s, 64)),
        new("nominalVoltage", Pub, true, [66], "Nominal voltage", s => Voltage(s, 66)),
        new("maximumVoltage", Pub, true, [65], "Maximum voltage", s => Voltage(s, 65)),
        new("originalPowerCapability", Pub, true, [67], "Original power capability", s => Fixed(s, 67, "wattValueAt80PercentStateOfCharge", "watt")),
        new("powerLimit", Pub, true, [70], "Power limit", PowerLimit),
        new("notInUseTemperatureRange", Pub, true, [IdleTest, 88, 89], "Temperature range when not in use", NotInUseTemperatureRange),
        new("commercialWarrantyPeriod", Pub, false, [19], "Commercial warranty period for calendar life (months)", Warranty),
        new("internalCellResistance", Pub, true, [78], "Internal resistance of a cell", s => Resistance(s, "ohmValueForBatteryCell")),
        new("internalPackResistance", Pub, true, [78], "Internal resistance of the pack", s => Resistance(s, "ohmValueForBatteryPack")),
        new("separateCollectionSymbol", Pub, true, [23], "Separate collection symbol", s => s.Value(23) is null ? null : JsonValue.Create(true)),
        new("chemicalSymbol", Pub, false, [Symbols], "Cadmium or lead symbol", ChemicalSymbol),
        new("euDeclarationOfConformity", Pub, true, [28], "EU declaration of conformity", s => Document(s, 28)),
        new("wasteBatteryPreventionManagementInfo", Pub, true, [.. Enumerable.Range(1011, 10)], "End-of-life texts", EndOfLife),

        // Public view, IND sub-group (pub-ind.schema.json): applies to batteries made for cycling use.
        new("expectedLifetimeCycles", Pub, false, [82], "Expected lifetime in cycles", s => WholeNumber(s, 82, s.Value(82), minimum: 1)),
        new("cycleLifeReferenceTest", Pub, false, [84], "Cycle-life reference test", s => LanguageText(s, 84, s.Value(84))),
        new("initialRoundTripEnergyEfficiency", Pub, false, [71], "Initial round trip energy efficiency", s => Fixed(s, 71, "percentageValue", "percent")),
        new("roundTripEfficiencyAtHalfCycleLife", Pub, false, [72], "Round trip energy efficiency at 50 % of cycle life", s => Fixed(s, 72, "percentageValue", "percent")),
        new("cycleLifeChargeCRate", Pub, false, [85], "Charge C-rate of relevant cycle-life test", s => Fixed(s, 85, "amperePerAmpereHourValue", "reciprocalHour")),

        // RES1 (res1-batteries.schema.json).
        new("detailedComposition", Res1, true, [43], "Detailed composition (cathode, anode, electrolyte)", DetailedComposition),
        new("sparePartReplacementDetails", Res1, true, [46, 47], "Spare parts document", SpareParts),
        new("dismantlingInformation", Res1, true, [45], "Dismantling information", s => Document(s, 45)),
        new("safetyMeasures", Res1, true, [48], "Safety measures", s => Document(s, 48)),

        // RES2 (res2-batteries.schema.json).
        new("complianceTestReportResults", Res2, true, [29], "Test reports proving compliance", s => Document(s, 29)),

        // RES3 (res3-batteries.schema.json and res3-ind.schema.json).
        new("roundTripEnergyEfficiency", Res3, false, [71], "Round trip energy efficiency", s => OriginalOnly(s, false, () => Fixed(s, 71, "percentageValue", "percent"))),
        new("roundTripEnergyEfficiencyFade", Res3, false, [74], "Energy round trip efficiency fade", s => Fixed(s, 74, "percentageValue", "percent")),
        new("batteryStatus", Res3, true, [22], "Battery status", s => Code(s, 22, Text(s.Value(22), "batteryStatusValues"), EuFormat.BatteryStatuses, EuFormat.BatteryStatusBase)),
        new("numberOfChargingCycles", Res3, false, [ChargingCycles, 83], "Charging cycles", s => Cycles(s, ChargingCycles)),
        new("numberOfDischargingCycles", Res3, false, [DischargingCycles, 83], "Discharging cycles", s => Cycles(s, DischargingCycles)),
        new("negativeEvents", Res3, false, [92], "Negative events (such as accidents)", NegativeEvents),
        new("environmentalConditionHistogramSet", Res3, false, [TemperatureHistogram], "Time at each temperature", TemperatureHistogramSet),
        new("stateOfChargeHistogram", Res3, false, [ChargeHistogram], "Time at each state of charge", s => Histogram(s, ChargeHistogram, Histograms.StateOfCharge) is { } histogram ? new JsonArray(histogram) : null),
        // #57 is public; RES3 repeats it for the battery's own data, so only a reader who sees that data (#22) gets it here.
        new("ratedCapacity", Res3, false, [57], "Rated capacity", s => s.Value(22) is null ? null : Measured(s, 57, "amperehourMiliamperehourValue", "ampereHourMiliamperehourUnit")),
        new("capacityFade", Res3, false, [59], "Capacity fade", s => Fixed(s, 59, "percentageValue", "percent")),
        new("powerCapability", Res3, false, [67], "Power", s => OriginalOnly(s, true, () => Fixed(s, 67, "wattValueAt80PercentStateOfCharge", "watt"))),
        new("powerFade", Res3, false, [69], "Power fade", s => Fixed(s, 69, "percentageValue", "percent")),
        new("internalResistance", Res3, false, [78], "Internal resistance", s => OriginalOnly(s, false, () => Resistance(s, "ohmValueForBatteryPack"))),
        new("internalResistanceIncrease", Res3, false, [79], "Internal resistance increase of the pack", s => Fixed(s, 79, "internalResistanceIncreaseValueForBatteryPack", "percent")),
        new("expectedLifetimeCyclesRest", Res3, false, [82], "Expected lifetime in cycles", s => OriginalOnly(s, false, () => WholeNumber(s, 82, s.Value(82), minimum: 1))),
        new("expectedLifetimeYears", Res3, false, [81], "Expected lifetime in years", s => WholeNumber(s, 81, s.Value(81), minimum: 1)),
    ];

    /// <summary>The field of this EU name.</summary>
    public static EuField Named(string name) => All.Single(field => field.Name == name);

    // ---- The mappings ----

    private static JsonNode? Code(EuSource s, int number, string? stored, IReadOnlyDictionary<string, string> codes, string prefix)
    {
        if (s.Value(number) is null)
        {
            return null;
        }

        if (stored is not null && codes.TryGetValue(stored, out var code))
        {
            return JsonValue.Create(prefix + code);
        }

        s.Lacks($"{EuSource.Named(number)} is {(stored is null ? "not in a form the EU view can read" : $"\"{stored}\", which the EU's list doesn't have")}");
        return null;
    }

    /// <summary>
    /// Decision 140 (c): the EU takes one spare-parts document with no extra field, so #46 "Part numbers for components" is
    /// sent when the battery has one and #47 "Information on sources of spare parts" otherwise. When both are there and
    /// differ, the page says that only one could be sent and which.
    /// </summary>
    private static JsonNode? SpareParts(EuSource s)
    {
        var parts = Document(s, 46);
        if (parts is null)
        {
            return Document(s, 47);
        }

        // The same document is the same address, or two uploads of the same file (the store's SHA-256 and length match).
        if (s.Value(47) is not null && !string.Equals(Text(s.Value(47), "url"), parts["url"]!.GetValue<string>(), StringComparison.Ordinal) && s.Answers.SparePartsSameFile != true)
        {
            s.Lacks($"only one document can be sent: {EuSource.Named(46)} was sent, {EuSource.Named(47)} wasn't");
        }

        return parts;
    }

    /// <summary>
    /// Decision 140 (d): power (#67), internal resistance (#78), round trip efficiency (#71) and expected lifetime in cycles
    /// (#82) are the model's starting values, and the EU's RES3 wants the battery's own. They are sent only while the
    /// battery's status (#22) is "original"; after a status change they are left out. Like the rated capacity they come
    /// from public values, so a reader who doesn't see the battery's own data (no #22) gets nothing of them.
    /// The first of the four, <paramref name="saysWhy"/>, lists one sentence about all four, and only when a status that
    /// isn't original really keeps a value the model has from being sent. A problem with one value is that field's own.
    /// </summary>
    private static JsonNode? OriginalOnly(EuSource s, bool saysWhy, Func<JsonNode?> map)
    {
        if (s.Value(22) is not { } status)
        {
            return null;
        }

        var kind = Status(status);
        if (kind == BatteryStatus.Original)
        {
            return map();
        }

        if (saysWhy && new[] { 67, 78, 71, 82 }.Any(number => s.Value(number) is not null))
        {
            const string Names = "Power, internal resistance, round-trip efficiency and expected lifetime in cycles are the model's starting values; ";
            s.LacksLine(kind == BatteryStatus.Changed
                ? Names + "after a status change the battery needs its own, so they aren't sent."
                : Names + "the battery's status isn't original, so they aren't sent.");
        }

        return null;
    }

    private enum BatteryStatus { Original, Changed, Unreadable }

    /// <summary>
    /// The battery's status as the EU view reads it for the four values: "original" (in any capitals, with spaces round it,
    /// or as the EU's code ending in "#original"), one of the four others (spelled "re-used" or "reused"), or neither.
    /// </summary>
    private static BatteryStatus Status(JsonNode status)
    {
        var text = Text(status, "batteryStatusValues") ?? Text(status);
        if (text is null)
        {
            return BatteryStatus.Unreadable;
        }

        var name = text[(text.LastIndexOf('#') + 1)..].Trim().ToLowerInvariant().Replace("-", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal);
        return name switch
        {
            "original" => BatteryStatus.Original,
            "reused" or "repurposed" or "remanufactured" or "waste" => BatteryStatus.Changed,
            _ => BatteryStatus.Unreadable,
        };
    }

    private static JsonNode? ManufacturerIdentification(EuSource s)
    {
        var stored = s.Value(15);
        var identification = new JsonObject();
        if (Text(stored, "name") is { } name)
        {
            identification["manufacturerName"] = name;
        }

        // O7: the app's one "registered trade name or trademark" is sent as the trade name.
        if (Text(stored, "registeredTradeNameOrRegisteredTrademark") is { } tradeName)
        {
            identification["manufacturerTradeName"] = tradeName;
        }

        return identification.Count > 0 ? identification : null;
    }

    private static JsonNode? ManufacturerContact(EuSource s)
    {
        var stored = s.Value(15);
        var contact = new JsonObject();
        if (Text(stored, "webAddress") is { } web)
        {
            if (IsWebAddress(web))
            {
                contact["manufacturerWebsite"] = web;
            }
            else
            {
                s.Lacks($"{EuSource.Named(15)}: the web address \"{web}\" isn't a full address (https://…)");
            }
        }

        if (Text(stored, "eMailAddress") is { } email)
        {
            var address = email.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? email[7..] : email;
            if (address.Contains('@', StringComparison.Ordinal) && !address.Any(char.IsWhiteSpace) && Uri.TryCreate($"mailto:{address}", UriKind.Absolute, out _))
            {
                contact["manufacturerEmail"] = $"mailto:{address}";
            }
            else
            {
                s.Lacks($"{EuSource.Named(15)}: the e-mail address \"{email}\" isn't one");
            }
        }

        return contact.Count > 0 ? contact : null;
    }

    private static JsonNode? BatteryIdentification(EuSource s)
    {
        var identification = new JsonObject();
        var model = Text(s.Value(10));
        var batch = Text(s.Value(BatchLabel));

        // The EU takes the model identifier only with a batch number (G14), so a model without its label is left out.
        if (model is not null && batch is not null)
        {
            identification["modelIdentifier"] = model;
            identification["batchNumber"] = batch;
        }
        else if (model is not null)
        {
            s.Lacks($"{EuSource.Named(BatchLabel)} is needed to send {EuSource.Named(10)}");
        }

        if (Text(s.Value(11)) is { } serial)
        {
            identification["serialNumber"] = serial;
        }

        return identification.Count > 0 ? identification : null;
    }

    private static JsonNode? ManufacturingPlace(EuSource s)
    {
        var city = Text(s.Value(City));
        var region = Text(s.Value(Region));
        var country = Text(s.Value(Country));
        if (country is null || !CountryCode().IsMatch(country))
        {
            s.Lacks(country is null ? $"no value in {EuSource.Named(Country)}" : $"{EuSource.Named(Country)} \"{country}\" isn't a three-letter country code");
        }

        if (city is null && region is null)
        {
            s.Lacks($"no value in {EuSource.Named(City)} or {EuSource.Named(Region)}");
        }

        if (s.Notes.Count > 0)
        {
            return null;
        }

        var place = new JsonObject();
        if (city is not null)
        {
            place["manufacturingCity"] = city;
        }

        if (region is not null)
        {
            place["manufacturingRegion"] = region;
        }

        place["manufacturingCountry"] = country;
        return place;
    }

    private static JsonNode? ManufacturingDate(EuSource s)
    {
        var date = Text(s.Value(17));
        if (date is null)
        {
            return null;
        }

        if (YearMonth().IsMatch(date))
        {
            return JsonValue.Create(date);
        }

        s.Lacks($"{EuSource.Named(17)} \"{date}\" isn't a year and month (2026-09)");
        return null;
    }

    /// <summary>A value whose unit the app stores beside it (kg or g, Ah or mAh); the EU's unit address for it.</summary>
    private static JsonNode? Measured(EuSource s, int number, string valueName, string unitName)
    {
        var stored = s.Value(number);
        if (stored is null)
        {
            return null;
        }

        if (Number(stored, valueName) is { } value && Text(stored, unitName) is { } unit && EuFormat.Units.TryGetValue(unit, out var code))
        {
            return UnitValue(code, value);
        }

        s.Lacks($"{EuSource.Named(number)} has no value with a unit the EU view knows");
        return null;
    }

    /// <summary>A value in the one unit its attribute has (%, W, Ohm, A/Ah); the EU's address for that unit.</summary>
    private static JsonNode? Fixed(EuSource s, int number, string valueName, string unit)
    {
        var stored = s.Value(number);
        if (stored is null)
        {
            return null;
        }

        if (Number(stored, valueName) is { } value)
        {
            return UnitValue(unit, value);
        }

        s.Lacks($"{EuSource.Named(number)} has no value");
        return null;
    }

    /// <summary>
    /// #78 in ohms, as stored. R2 round two, L5: a value of 0 ohm or less is never sent: before R1 a milliohm value could
    /// only be stored as a whole 0 ohm (D06), which the EU's checks would take as a real value.
    /// </summary>
    private static JsonNode? Resistance(EuSource s, string valueName)
    {
        if (Fixed(s, 78, valueName, "ohm") is not JsonObject value)
        {
            return null;
        }

        var ohms = Number(value, "value")!.Value;
        return ohms > 0
            ? value
            : Lacking(s, $"{EuSource.Named(78)} is {ohms.ToString(System.Globalization.CultureInfo.InvariantCulture)} ohm: enter it in ohms with decimals");
    }

    private static JsonNode? WholeNumber(EuSource s, int number, JsonNode? stored, int minimum)
    {
        if (stored is null)
        {
            return null;
        }

        if (Number(stored) is { } value && value == decimal.Truncate(value) && value >= minimum && value <= long.MaxValue)
        {
            return JsonValue.Create((long)value);
        }

        s.Lacks($"{EuSource.Named(number)} isn't a whole number of at least {minimum}");
        return null;
    }

    private static JsonNode? Chemistry(EuSource s)
    {
        var stored = s.Value(41);
        if (stored is null)
        {
            return null;
        }

        if (Text(stored, "chemicalCodeValue") is { } chemistry && EuFormat.Chemistries.TryGetValue(chemistry, out var code))
        {
            return new JsonArray(JsonValue.Create(EuFormat.ChemistryBase + code));
        }

        s.Lacks($"{EuSource.Named(41)} isn't one of the EU's chemistries");
        return null;
    }

    private static JsonNode? HazardousSubstances(EuSource s)
    {
        if (s.Value(44) is not { } stored)
        {
            return null;
        }

        // R2 round two, L4: the EU's field is the hazardous substances "other than mercury, cadmium or lead"; those are
        // carried by the cadmium or lead symbol (E9). Matched by CAS number first, then by the element's name.
        var names = (stored as JsonArray ?? [])
            .Where(substance => !MercuryCadmiumOrLead(substance))
            .Select(substance => Text(substance, "chemicalName") ?? Text(substance))
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (names.Length == 0)
        {
            s.Lacks($"{EuSource.Named(44)} names no substance other than mercury, cadmium or lead");
            return null;
        }

        return new JsonArray(names.Select(name => (JsonNode)JsonValue.Create(name)!).ToArray());
    }

    /// <summary>The CAS numbers of mercury, cadmium and lead, the three the EU's hazardous substances leave out.</summary>
    private static readonly HashSet<string> MercuryCadmiumLeadCas = new(StringComparer.Ordinal) { "7439-97-6", "7440-43-9", "7439-92-1" };

    private static readonly System.Text.RegularExpressions.Regex MercuryCadmiumLeadName = new(
        @"^(mercury|cadmium|lead)(\s*\((hg|cd|pb)\))?$", System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static bool MercuryCadmiumOrLead(JsonNode? substance)
    {
        if (Text(substance, "identifier") is { } identifier && string.Equals(Text(substance, "identifierType"), "CAS No", StringComparison.Ordinal))
        {
            return MercuryCadmiumLeadCas.Contains(identifier);
        }

        return (Text(substance, "chemicalName") ?? Text(substance)) is { } name && MercuryCadmiumLeadName.IsMatch(name);
    }

    /// <summary>G18: the agent and its fire class as one text.</summary>
    private static JsonNode? ExtinguishingAgent(EuSource s)
    {
        var stored = s.Value(26);
        if (stored is null)
        {
            return null;
        }

        if (stored is JsonObject { } parts && Text(parts, "extinguishingAgent") is { } agent)
        {
            return PassportLanguage.Map(Text(parts, "agentFireClass") is { } fireClass ? $"{agent} (fire class {fireClass})" : agent);
        }

        return LanguageText(s, 26, stored) ?? (s.Notes.Count > 0 ? null : Lacking(s, $"{EuSource.Named(26)} names no agent"));
    }

    /// <summary>#42 as the EU's addresses, each once; a name off the EU's list is left out and named (R1 keeps it as stored).</summary>
    private static JsonNode? CriticalRawMaterials(EuSource s)
    {
        if (s.Value(42) is not { } stored)
        {
            return null;
        }

        var found = new List<string>();
        foreach (var entry in stored as JsonArray ?? [stored.DeepClone()])
        {
            var name = Text(entry);
            if (EuCodeLists.FindRawMaterial(name) is { } address)
            {
                if (!found.Contains(address, StringComparer.Ordinal))
                {
                    found.Add(address);
                }
            }
            else
            {
                s.Lacks($"{EuSource.Named(42)}: \"{name ?? entry?.ToJsonString()}\" isn't on the EU's list");
            }
        }

        if (found.Count == 0)
        {
            s.Lacks($"{EuSource.Named(42)} names none from the EU's list");
            return null;
        }

        return new JsonArray(found.Select(address => (JsonNode)JsonValue.Create(address)!).ToArray());
    }

    private static JsonNode? Voltage(EuSource s, int number)
    {
        var stored = s.Value(number);
        if (stored is null)
        {
            return null;
        }

        if (Number(stored, "voltValue") is not { } value)
        {
            s.Lacks($"{EuSource.Named(number)} has no value");
            return null;
        }

        if (Number(stored, "temperatureRangeLowerBoundaryValue") is not { } lower || Number(stored, "temperatureRangeUpperBoundaryValue") is not { } upper)
        {
            s.Lacks($"{EuSource.Named(number)} lacks the test temperatures");
            return null;
        }

        var voltage = UnitValue("volt", value);
        voltage["valueRange"] = TemperatureRange(lower, upper);
        return voltage;
    }

    private static JsonNode? PowerLimit(EuSource s)
    {
        var stored = s.Value(70);
        if (stored is null)
        {
            return null;
        }

        if (Number(stored, "wattValue") is not { } value)
        {
            s.Lacks($"{EuSource.Named(70)} has no value");
            return null;
        }

        var limit = UnitValue("watt", value);
        if (Number(stored, "temperatureRangeLowerBoundaryValue") is { } lower && Number(stored, "temperatureRangeUpperBoundaryValue") is { } upper)
        {
            limit["valueRange"] = TemperatureRange(lower, upper);
        }

        return new JsonArray(limit);
    }

    private static JsonNode? NotInUseTemperatureRange(EuSource s)
    {
        var test = LanguageText(s, IdleTest, s.Value(IdleTest));
        var lower = Number(s.Value(88), "celsiusValue");
        var upper = Number(s.Value(89), "celsiusValue");
        foreach (var (missing, number) in new[] { (test is null && s.Value(IdleTest) is null, IdleTest), (lower is null, 88), (upper is null, 89) })
        {
            if (missing)
            {
                s.Lacks($"no value in {EuSource.Named(number)}");
            }
        }

        return test is null || lower is null || upper is null
            ? null
            : new JsonObject { ["notInUseTemperatureRangeTest"] = test, ["valueRange"] = TemperatureRange(lower.Value, upper.Value) };
    }

    /// <summary>G25: the warranty in whole months; left out when the battery has none (#19 empty).</summary>
    private static JsonNode? Warranty(EuSource s)
    {
        if (Text(s.Value(19)) is not { } duration)
        {
            return s.Value(19) is null ? null : Lacking(s, $"{EuSource.Named(19)} isn't a duration");
        }

        return Months(duration) is { } months
            ? JsonValue.Create((long)months)
            : Lacking(s, $"{EuSource.Named(19)} \"{duration}\" isn't in whole years or months (P8Y, P24M)");
    }

    /// <summary>E9 as the EU's addresses; the EU's "none" symbol when the model answers that its cadmium and lead are below the limits.</summary>
    private static JsonNode? ChemicalSymbol(EuSource s)
    {
        if (s.Value(Symbols) is { } stored)
        {
            var symbols = (stored as JsonArray ?? [stored.DeepClone()]).Select(entry => EuCodeLists.FindChemicalSymbol(Text(entry))).ToArray();
            if (symbols.Any(symbol => symbol is null) || symbols.Length == 0)
            {
                return Lacking(s, $"{EuSource.Named(Symbols)} isn't the cadmium or lead symbol");
            }

            return new JsonArray(symbols.Distinct(StringComparer.Ordinal).Select(symbol => (JsonNode)JsonValue.Create(symbol!)!).ToArray());
        }

        return s.Answers.CadmiumOrLeadAboveLimit == false ? new JsonArray(JsonValue.Create(EuFormat.NoneSymbol)) : null;
    }

    private static JsonNode? EndOfLife(EuSource s)
    {
        var texts = new JsonObject();
        for (var index = 0; index < AttributeCatalog.EndOfLifeTexts.Count; index++)
        {
            var number = 1011 + index;
            if (LanguageText(s, number, s.Value(number)) is { } text)
            {
                texts[AttributeCatalog.EndOfLifeTexts[index].Property] = text;
            }
            else if (s.Value(number) is null)
            {
                s.Lacks($"no value in {EuSource.Named(number)}");
            }
        }

        return texts.Count == AttributeCatalog.EndOfLifeTexts.Count ? texts : null;
    }

    /// <summary>G29: the list of materials as one text.</summary>
    private static JsonNode? DetailedComposition(EuSource s)
    {
        var stored = s.Value(43);
        if (stored is JsonArray materials)
        {
            var lines = materials.Select(Text).OfType<string>().ToArray();
            return lines.Length > 0 ? PassportLanguage.Map(string.Join("; ", lines)) : Lacking(s, $"{EuSource.Named(43)} lists nothing");
        }

        return stored is null ? null : LanguageText(s, 43, stored) ?? (s.Notes.Count > 0 ? null : Lacking(s, $"{EuSource.Named(43)} lists nothing"));
    }

    /// <summary>
    /// Decision 123: each field from its own count (E23, E24); a battery that only has the combined count (#83, G33)
    /// sends that number in both. A count measured before #83 isn't in the passport (PassportAssembler), so the newer
    /// combined count is sent then too.
    /// </summary>
    private static JsonNode? Cycles(EuSource s, int own)
    {
        var number = s.Value(own) is not null ? own : 83;
        return s.Value(number) is { } stored && WholeNumber(s, number, stored, minimum: 0) is { } count ? new JsonArray(count) : null;
    }

    /// <summary>G33: #92 is a link to the battery's accident reports; the EU wants a text, so the text names the page.</summary>
    private static JsonNode? NegativeEvents(EuSource s)
    {
        var stored = s.Value(92);
        if (stored is null)
        {
            return null;
        }

        if (Text(stored, "url") is { } url && IsWebAddress(url))
        {
            return PassportLanguage.Map($"{Text(stored, "resourceTitle") ?? "Accident reports"}: {url}");
        }

        return LanguageText(s, 92, stored) ?? (s.Notes.Count > 0 ? null : Lacking(s, $"{EuSource.Named(92)} has no full web address"));
    }

    /// <summary>
    /// Package HI: the temperature histogram (E21) as the EU's set of environmental-condition histograms, with the
    /// temperature as its one observed characteristic.
    /// </summary>
    private static JsonNode? TemperatureHistogramSet(EuSource s)
    {
        if (Histogram(s, TemperatureHistogram, Histograms.Temperature) is not { } histogram)
        {
            return null;
        }

        var withCharacteristic = new JsonObject { ["observedCharacteristic"] = EuFormat.Temperature };
        foreach (var (name, value) in histogram)
        {
            withCharacteristic[name] = value?.DeepClone();
        }

        return new JsonObject { ["environmentalConditionHistogram"] = new JsonArray(withCharacteristic) };
    }

    /// <summary>
    /// A histogram in the EU's shape (<c>histogram</c>): the bands' edges in their unit and each band's time in hours, as
    /// the EU's list of units has no seconds. The edges come from the bands (confirmed by Scania's specification, 14 Dec) (<see cref="Histograms"/>), the
    /// open first and last temperature bands with their nominal edges, as the EU wants both edges of every band.
    /// </summary>
    private static JsonObject? Histogram(EuSource s, int number, HistogramShape shape)
    {
        var stored = s.Value(number);
        if (stored is null)
        {
            return null;
        }

        if (Histograms.SecondsPerBand(shape, stored) is not { } seconds)
        {
            s.Lacks($"{EuSource.Named(number)} {Histograms.Problem(shape, stored)}");
            return null;
        }

        return new JsonObject
        {
            ["binRangeUnit"] = EuFormat.Unit(shape.BandUnit),
            ["binValueUnit"] = EuFormat.Unit("hour"),
            ["bin"] = new JsonArray(shape.Bands.Select((band, index) => (JsonNode)new JsonObject
            {
                ["lowerBound"] = band.Lower,
                ["upperBound"] = band.Upper,
                ["binValue"] = Histograms.EuHours(seconds[index]),
            }).ToArray()),
        };
    }

    private static JsonNode? Lacking(EuSource s, string why)
    {
        s.Lacks(why);
        return null;
    }

    private static readonly System.Text.RegularExpressions.Regex CountryPattern = new("^[A-Z]{3}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    private static readonly System.Text.RegularExpressions.Regex YearMonthPattern = new(@"^\d{4}-\d{2}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static System.Text.RegularExpressions.Regex CountryCode() => CountryPattern;

    private static System.Text.RegularExpressions.Regex YearMonth() => YearMonthPattern;
}
