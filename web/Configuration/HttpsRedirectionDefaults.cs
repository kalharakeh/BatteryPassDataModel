// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Configuration;

/// <summary>
/// TLS terminates at the Elastic Beanstalk load balancer, so Kestrel only ever
/// listens on plain HTTP. That means ASP.NET Core cannot infer the public HTTPS
/// port from its own bindings, and <c>UseHttpsRedirection</c> quietly does nothing
/// unless it is told explicitly.
///
/// This is the port clients connect to, not the port the application listens on.
/// </summary>
public static class HttpsRedirectionDefaults
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    public const int PublicHttpsPort = 443;
}
