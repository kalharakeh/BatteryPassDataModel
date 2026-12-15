// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BatteryPassWeb.Controllers;

/// <summary>What the About page shows: the app's version (its build's date when no version was given) and who made it.</summary>
public sealed record AboutPage(string Version, bool Altered = false);

/// <summary>"About Battery Pass" in the account menu (decision 142c): for every signed-in role, small print only.</summary>
[Authorize]
[Route("about")]
public sealed class AboutController : Controller
{
    // Author: Kassem Al-Harakeh.
    [HttpGet("")]
    public IActionResult Index() => View(new AboutPage(
        Version(typeof(AboutController).Assembly),
        HttpContext.RequestServices.GetService<BatteryPassWeb.Configuration.AuthorshipState>()?.Altered == true));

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
