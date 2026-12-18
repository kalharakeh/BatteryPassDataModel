// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Services;
using MongoDB.Driver;

namespace CheckDuplicateEmails;

/// <summary>
/// The check before the update that makes e-mail addresses unique (decision 138, point 5). It lists the addresses two or
/// more accounts share, capitals and outer spaces aside, exactly as the app finds them at start, and changes nothing:
/// it only reads the users collection. Passwords and tokens are never read out.
/// </summary>
public static class App
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    /// <summary>No two accounts share an address: the update can make addresses unique.</summary>
    public const int None = 0;

    /// <summary>Some addresses are shared: the app will warn at start and make no index until they are sorted out.</summary>
    public const int Found = 1;

    /// <summary>The database settings are missing or the database can't be reached.</summary>
    public const int Refused = 2;

    public const string NoneWords = "No two accounts share an e-mail address. The update can make addresses unique.";

    public static async Task<int> RunAsync(IReadOnlyDictionary<string, string?> environment, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(output);
        var uri = environment.GetValueOrDefault("MONGODB_URI")?.Trim();
        var databaseName = environment.GetValueOrDefault("MONGODB_DB")?.Trim();
        if (string.IsNullOrEmpty(uri) || string.IsNullOrEmpty(databaseName))
        {
            await output.WriteLineAsync("Set MONGODB_URI and MONGODB_DB to the app's database first (check-duplicate-emails.ps1 asks for them).");
            return Refused;
        }

        IReadOnlyList<ClusterRepository.DuplicateEmail> duplicates;
        try
        {
            var settings = MongoClientSettings.FromConnectionString(uri);
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(10);
            settings.ReadPreference = ReadPreference.SecondaryPreferred;
            var database = new MongoClient(settings).GetDatabase(databaseName);
            duplicates = await ClusterRepository.FindDuplicateEmailsAsync(database);
        }
        catch (Exception exception) when (exception is MongoException or TimeoutException or ArgumentException or FormatException)
        {
            await output.WriteLineAsync($"The database couldn't be read: {exception.GetType().Name}. Nothing was changed.");
            return Refused;
        }

        await output.WriteLineAsync($"Database {databaseName}: only read, nothing changed.");
        if (duplicates.Count == 0)
        {
            await output.WriteLineAsync(NoneWords);
            return None;
        }

        await output.WriteLineAsync($"{duplicates.Count} {(duplicates.Count == 1 ? "address is" : "addresses are")} shared by two or more accounts (capitals and outer spaces aside):");
        foreach (var duplicate in duplicates)
        {
            await output.WriteLineAsync($"  {duplicate.Address}: {duplicate.AsStored.Count} accounts ({string.Join(", ", duplicate.AsStored)})");
        }

        await output.WriteLineAsync("The app warns at start and doesn't make addresses unique while an address has two accounts.");
        await output.WriteLineAsync($"{ClusterRepository.DuplicateEmailsAdvice}.");
        return Found;
    }
}
