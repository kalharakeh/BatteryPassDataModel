// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Security.Claims;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Models.ViewModels;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using MongoDB.Bson;

namespace BatteryPassWeb.Controllers;

[Route("login")]
public class LoginController : Controller
{
    // Battery Pass · Kassem Al-Harakeh
    private readonly AuthService _authService;
    private readonly ApplicationAuditService _applicationAuditService;
    private readonly AuthenticationSessionService _authenticationSessionService;
    private readonly string _passwordHelpEmail;

    public LoginController(
        AuthService authService,
        ApplicationAuditService applicationAuditService,
        AuthenticationSessionService authenticationSessionService,
        IOptions<BatteryPassOptions>? options = null)
    {
        _authService = authService;
        _applicationAuditService = applicationAuditService;
        _authenticationSessionService = authenticationSessionService;
        _passwordHelpEmail = options?.Value.PasswordHelpEmail ?? string.Empty;
    }

    [HttpGet("")]
    public IActionResult Index([FromQuery] string? next, [FromQuery] string? returnUrl, [FromQuery] bool switchAccount)
    {
        var safeReturnUrl = SafeInteractiveReturnUrl(next) ?? SafeInteractiveReturnUrl(returnUrl);
        if (User.Identity?.IsAuthenticated == true && !switchAccount)
        {
            return Redirect(safeReturnUrl ?? StartPage(User));
        }

        return View(new LoginViewModel { ReturnUrl = safeReturnUrl ?? string.Empty, PasswordHelpEmail = _passwordHelpEmail });
    }

    [HttpPost("")]
    [EnableRateLimiting(SecurityRateLimitPolicyNames.Login)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Index(LoginViewModel model, CancellationToken cancellationToken)
    {
        var loginResult = await _authService.AuthenticateLoginAsync(model.Email, model.Password, Sender(HttpContext), cancellationToken);
        if (loginResult.Status == LoginAuthenticationStatus.RequiresTemporaryPasswordChange)
        {
            return View("ChangeTemporaryPassword", new TemporaryPasswordChangeViewModel
            {
                Email = loginResult.Email,
                StatusMessage = "You must choose a new password before continuing."
            });
        }

        if (loginResult.Status != LoginAuthenticationStatus.Authenticated || loginResult.Principal == null)
        {
            model.ErrorMessage = SignInAttempts.Words; // the same words for every refusal (H1 round two)
            model.PasswordHelpEmail = _passwordHelpEmail;
            return View(model);
        }

        var principal = loginResult.Principal;
        await _authenticationSessionService.SignInAsync(HttpContext, principal, cancellationToken);

        var safeReturnUrl = SafeInteractiveReturnUrl(model.ReturnUrl);
        if (!string.IsNullOrWhiteSpace(safeReturnUrl))
        {
            return Redirect(safeReturnUrl);
        }

        return Redirect(StartPage(principal));
    }

    // Decision 144: there is no "Forgot password" request any more (its POST address is gone): the app sends no
    // e-mail. The log-in page's link opens the person's own mail program instead, and an admin sets a temporary password.

    [HttpGet("change-temporary-password")]
    public IActionResult ChangeTemporaryPassword()
    {
        return View(new TemporaryPasswordChangeViewModel());
    }

    [HttpPost("change-temporary-password")]
    [EnableRateLimiting(SecurityRateLimitPolicyNames.Login)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeTemporaryPassword(TemporaryPasswordChangeViewModel model, CancellationToken cancellationToken)
    {
        if (!model.Password.Equals(model.PasswordConfirmation, StringComparison.Ordinal))
        {
            model.ErrorMessage = "Passwords do not match.";
            model.Password = string.Empty;
            model.PasswordConfirmation = string.Empty;
            return View(model);
        }

        if (AuthService.NewPasswordProblem(model.Password) is { } problem)
        {
            model.ErrorMessage = problem;
            model.Password = string.Empty;
            model.PasswordConfirmation = string.Empty;
            return View(model);
        }

        var use = await _authService.ConsumeOneTimePasswordAsync(
            model.Email,
            model.TemporaryPassword,
            model.Password,
            cancellationToken);
        if (use == OneTimePasswordUse.Refused)
        {
            model.ErrorMessage = "The temporary password is invalid or expired.";
            model.TemporaryPassword = string.Empty;
            model.Password = string.Empty;
            model.PasswordConfirmation = string.Empty;
            return View(model);
        }

        TempData["PasswordChangedMessage"] = "Password changed. Log in with your new password.";
        await _applicationAuditService.AppendApplicationAuditEventAsync(
            "security.password.changed",
            model.Email.Trim().ToLowerInvariant(),
            "account",
            "login",
            "Password changed through temporary password flow.",
            new BsonDocument { ["email"] = model.Email.Trim().ToLowerInvariant() },
            "account",
            model.Email.Trim().ToLowerInvariant(),
            cancellationToken: cancellationToken);
        if (use == OneTimePasswordUse.FirstPasswordChosen)
        {
            // G5a: the invited person signed in for the first time and chose their own password.
            await _applicationAuditService.AppendApplicationAuditEventAsync(
                Invitations.AcceptedEvent,
                model.Email.Trim().ToLowerInvariant(),
                "account",
                "login",
                "Logged in for the first time and chose a password.",
                new BsonDocument { ["email"] = model.Email.Trim().ToLowerInvariant() },
                "account",
                model.Email.Trim().ToLowerInvariant(),
                cancellationToken: cancellationToken);
        }

        return Redirect("/login");
    }

    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Redirect("/");
    }

    /// <summary>
    /// Where signing in leads when no page was asked for (finding U31): the team's "To do" page (U05), a customer admin's
    /// Admin → Batteries (decision 124), the Registry for everyone else signed in (U01), the home page's search for a visitor.
    /// </summary>
    public static string StartPage(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated != true ? "/"
        : AccessControlService.SeesTeamPages(user) ? "/admin/start"
        : AccessControlService.BatteryListFor(user);

    /// <summary>The sender a sign-in counts against: the client address exactly as the sign-in rate limiter takes it (H1 round two).</summary>
    public static string Sender(HttpContext context) => context.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    private string? SafeInteractiveReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrWhiteSpace(returnUrl) || !Url.IsLocalUrl(returnUrl))
        {
            return null;
        }

        var pathOnly = returnUrl.Split('?', '#')[0];
        if (pathOnly.Equals("/api", StringComparison.OrdinalIgnoreCase)
            || pathOnly.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return returnUrl;
    }
}
