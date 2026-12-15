// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BatteryPassWeb.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthApiController : ControllerBase
{
    // K. Al-Harakeh / Battery Pass
    private readonly AuthService _authService;
    private readonly AuthenticationSessionService _authenticationSessionService;

    public AuthApiController(AuthService authService, AuthenticationSessionService authenticationSessionService)
    {
        _authService = authService;
        _authenticationSessionService = authenticationSessionService;
    }

    [HttpPost("login")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(SecurityRateLimitPolicyNames.Login)]
    public async Task<IActionResult> Login([FromForm] string? email, [FromForm] string? password, [FromForm] string? next, CancellationToken cancellationToken)
    {
        var safeNext = SafeInteractiveReturnUrl(next);
        var principal = await _authService.AuthenticateAsync(email ?? string.Empty, password ?? string.Empty, LoginController.Sender(HttpContext), cancellationToken);
        if (principal == null)
        {
            return Redirect($"/login?error=invalid{(string.IsNullOrWhiteSpace(safeNext) ? string.Empty : $"&next={Uri.EscapeDataString(safeNext)}")}");
        }

        await _authenticationSessionService.SignInAsync(HttpContext, principal, cancellationToken);

        if (!string.IsNullOrWhiteSpace(safeNext))
        {
            return Redirect(safeNext);
        }

        return Redirect(LoginController.StartPage(principal));
    }

    [HttpPost("logout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Redirect("/");
    }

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
