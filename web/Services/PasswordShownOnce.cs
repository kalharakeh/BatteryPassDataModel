// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace BatteryPassWeb.Services;

/// <summary>
/// A one-time or temporary password shown once to the admin who made it (decision 144): the app sends no e-mail, so the
/// admin gives it to the person. It rides to the next page in TempData (the browser's encrypted, single-read TempData cookie
/// over https), is shown there once by <c>_PasswordShownOnce</c> with a copy button, and that page is never cached. It is
/// never stored in the database (only its hash), never logged, and never in an address or an audit line.
/// </summary>
public static class PasswordShownOnce
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    public const string PasswordKey = "ShownPassword";
    public const string LineKey = "ShownPasswordLine";

    public static void Put(ITempDataDictionary tempData, OneTimePassword password, string line)
    {
        ArgumentNullException.ThrowIfNull(tempData);
        ArgumentNullException.ThrowIfNull(password);
        tempData[PasswordKey] = password.Password;
        tempData[LineKey] = line;
    }
}
