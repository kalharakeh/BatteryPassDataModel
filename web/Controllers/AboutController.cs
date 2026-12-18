// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Reflection;
using BatteryPassWeb.Dpp.Access;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Controllers;

/// <summary>
/// What the About page shows: the app's version (its build's date when no version was given), who made it, and what the
/// signed-in reader sees in a passport (decision 147); null when the reader is unknown.
/// </summary>
public sealed record AboutPage(string Version, bool Altered = false, AboutReader? Reader = null);

/// <summary>The About page's "Your view" box: what this reader is called, what they see in a passport and what else they can do.</summary>
public sealed record AboutReader(string Role, IReadOnlyList<string> Sees, IReadOnlyList<string> Does)
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>
    /// The box for a reader, from the same roles as the passport's rules (<see cref="AudienceRules"/>): the strongest role
    /// counts. The words follow the passport's own part names: the public part, "Condition and use", "Dismantling and
    /// safety" and "Test reports".
    /// </summary>
    /// <summary>"Team (view only)" on About → "Your view" (decision 149).</summary>
    public const string ViewOnlySentence = "See everything the Scania team sees: the batteries, the battery IDs, the families, the clusters, the users and the audit log. You can't change anything.";

    /// <summary>"Team member" on About → "Your view" (decision 149a).</summary>
    public const string TeamMemberSentence = "Read everything the Scania team sees: the batteries, the battery IDs, the families, the clusters, the users and the audit log. Act for any customer on the customer admin pages: its batteries, users and API tokens.";

    public static AboutReader For(Reader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var roles = reader.Roles;
        const string Public = "The public part of every passport, as anyone who scans the QR code sees it.";
        if (roles.Contains(ReaderRole.Team) && reader.ViewOnly)
        {
            return new("the Scania team, view only", ["Every part of every passport: the public part, Condition and use (with the live values), Dismantling and safety, and Test reports."],
                [ViewOnlySentence]);
        }

        if (roles.Contains(ReaderRole.Team) && reader.TeamMember)
        {
            return new("a Scania team member", ["Every part of every passport: the public part, Condition and use (with the live values), Dismantling and safety, and Test reports."],
                [TeamMemberSentence]);
        }

        if (roles.Contains(ReaderRole.Team))
        {
            return new("the Scania team admin", ["Every part of every passport: the public part, Condition and use (with the live values), Dismantling and safety, and Test reports."],
                ["Create batteries and publish their passports, correct values and change a battery's status.", "Look after the families, the customers, the users and the guests.", "Read the audit log of every change."]);
        }

        if (roles.Contains(ReaderRole.MarketSurveillance))
        {
            return new("a market surveillance authority", ["Every part of every passport: the public part, Condition and use (with the live values), Dismantling and safety, and Test reports."],
                ["Mark a passport as invalid, with your reason; the public page then says so."]);
        }

        if (roles.Contains(ReaderRole.Commission) || roles.Contains(ReaderRole.NotifiedBody))
        {
            return new(roles.Contains(ReaderRole.Commission) ? "the European Commission" : "a notified body",
                [Public, "Dismantling and safety: detailed composition, part numbers, dismantling and safety information.", "Test reports: the results of the tests behind the passport's values."],
                []);
        }

        if (roles.Contains(ReaderRole.ClusterAdmin) || roles.Contains(ReaderRole.ClusterUser))
        {
            var admin = roles.Contains(ReaderRole.ClusterAdmin);
            return new(admin ? "your company's administrator" : "a user at your company",
                ["For your company's batteries: the public part, Condition and use (with the live values), and Dismantling and safety.", "For other companies' batteries: the public part only."],
                admin
                    ? ["Correct live values, add accident reports, change a battery's status and hand a battery over to another customer, once the Scania team has recorded your company's written authorisation.", "Look after your company's users, guests and API tokens."]
                    : ["Your company's administrators correct live values, add accident reports, change a battery's status and hand batteries over: ask them."]);
        }

        if (GuestAccess.IsGuest(reader))
        {
            return new("a guest",
                ["For the batteries you were given access to: what that company's users see, until the last day of your access.", "For every other battery: the public part only."],
                []);
        }

        var groups = new List<string>();
        if (roles.Contains(ReaderRole.LiRepair)) groups.Add("repairers");
        if (roles.Contains(ReaderRole.LiRecycling)) groups.Add("recyclers");
        if (roles.Contains(ReaderRole.LiTreatment)) groups.Add("treatment facilities");
        if (groups.Count > 0)
        {
            var who = string.Join(" and ", groups);
            return new($"one of the {who} with a legitimate interest",
                [Public, $"Dismantling and safety: the values the regulation shares with {who}, such as how to take the battery apart safely."],
                []);
        }

        return new("a signed-in reader", [Public], []);
    }
}

/// <summary>"About Battery Pass" in the account menu (decision 142c): for every signed-in role, about the battery passport and the reader's own view (decision 147).</summary>
[Authorize]
[Route("about")]
public sealed class AboutController : Controller
{
    // Author: Kassem Al-Harakeh.
    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var readers = HttpContext.RequestServices.GetService<DppReaders>();
        var reader = readers is null ? null : AboutReader.For(await readers.ForAsync(User, cancellationToken));
        return View(new AboutPage(
            Version(typeof(AboutController).Assembly),
            HttpContext.RequestServices.GetService<BatteryPassWeb.Configuration.AuthorshipState>()?.Altered == true,
            reader));
    }

    /// <summary>The version given at build time (<c>-p:Version=3.24.0</c>), or else the build's date.</summary>
    public static string Version(Assembly assembly)
    {
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0];
        if (!string.IsNullOrWhiteSpace(informational) && informational != "1.0.0")
        {
            return informational;
        }

        // The program file's date: the .dll beside the app, or the single-file .exe of the portable package (whose assemblies have no path).
        var dll = Path.Combine(AppContext.BaseDirectory, $"{assembly.GetName().Name}.dll");
        var file = System.IO.File.Exists(dll) ? dll : Environment.ProcessPath;
        var built = string.IsNullOrEmpty(file) ? DateTime.UtcNow : System.IO.File.GetLastWriteTimeUtc(file);
        return $"build of {built.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture)}";
    }
}
