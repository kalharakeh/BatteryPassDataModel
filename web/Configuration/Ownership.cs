// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
namespace BatteryPassWeb.Configuration;

/// <summary>
/// The owner's one ownership string (decision 142). It rides in the X-Author and X-Copyright headers of every response, in a
/// hidden comment in the layout's head and in one line of the start-up log. Plain ASCII, as a header value must be.
/// </summary>
public static class Ownership
{
    // Part of Battery Pass, by Kassem Al-Harakeh.
    public const string Author = "Kassem Al-Harakeh";

    public const string Copyright = "Battery Pass (c) 2026 Kassem Al-Harakeh (kassem.elharakeh@gmail.com). Proprietary - all rights reserved.";

    public const string AuthorHeader = "X-Author";

    public const string CopyrightHeader = "X-Copyright";

    public static void ApplyHeaders(HttpResponse response)
    {
        response.Headers[AuthorHeader] = Author;
        response.Headers[CopyrightHeader] = Copyright;
    }

    /// <summary>
    /// Right after the security headers, and written the same way, when the response starts: an error page, a static file,
    /// a download, the health check and a redirect carry them too. They add two headers and change nothing else.
    /// </summary>
    public static IApplicationBuilder UseOwnershipHeaders(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                ApplyHeaders(context.Response);
                return Task.CompletedTask;
            });
            return next(context);
        });
}
