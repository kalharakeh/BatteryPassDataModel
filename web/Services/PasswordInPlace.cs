// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BatteryPassWeb.Services;

/// <summary>
/// Decision 145, item 4: a password made on a users page is shown in place, without reloading the page. The page's script
/// posts the same form with <see cref="Header"/>; the action runs exactly as before (same checks, same audit line), and
/// where it would send the browser on to the next page with the password in TempData, this answers with JSON instead:
/// the words, the password and its give-line, read from TempData and taken out of it, so the next page doesn't show
/// them again. The answer is never cached; the password is in its body only, never in an address, a header or the log.
/// Without the header (no JavaScript) the action redirects as before and the next page shows the password once.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class PasswordInPlaceAttribute : ActionFilterAttribute
{
    // Kassem Al-Harakeh: the password goes to the admin who made it, once.
    /// <summary>The request header the users pages' script sends.</summary>
    public const string Header = "X-Bp-Password-In-Place";

    public override void OnActionExecuted(ActionExecutedContext context)
    {
        if (context.Controller is not Controller controller
            || !HttpMethods.IsPost(context.HttpContext.Request.Method)
            || context.HttpContext.Request.Headers[Header] != "1")
        {
            return;
        }

        string? Take(string key)
        {
            var value = controller.TempData[key] as string;
            controller.TempData.Remove(key);
            return value;
        }

        var next = context.Result switch
        {
            RedirectResult redirect => redirect.Url,
            LocalRedirectResult local => local.Url,
            _ => null,
        };
        if (next is null)
        {
            return; // not one of the answers this knows: the page reloads as before
        }

        var error = Take("ErrorMessage");
        var answer = new PasswordInPlaceAnswer(
            error is null,
            Take("StatusMessage"),
            error,
            Take(PasswordShownOnce.PasswordKey),
            Take(PasswordShownOnce.LineKey),
            next);
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        context.HttpContext.Response.Headers.Pragma = "no-cache";
        context.Result = new JsonResult(answer);
    }
}

/// <summary>What a users page's script puts into the row: the words, and the password shown once with its give-line.</summary>
public sealed record PasswordInPlaceAnswer(bool Ok, string? Message, string? Error, string? Password, string? Line, string Next)
{
    /// <summary>Never the password: an answer written to a log or a test's output says only whether it held one.</summary>
    public override string ToString() => $"PasswordInPlaceAnswer {{ Ok = {Ok}, Message = {Message}, Error = {Error}, Password = {(Password is null ? "none" : "(hidden)")}, Next = {Next} }}";
}
