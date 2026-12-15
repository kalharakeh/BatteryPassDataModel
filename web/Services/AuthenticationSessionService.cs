// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace BatteryPassWeb.Services;

public sealed class AuthenticationSessionService
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    private readonly ApplicationSettingsService _applicationSettingsService;
    private readonly AuthService _authService;

    public AuthenticationSessionService(ApplicationSettingsService applicationSettingsService, AuthService authService)
    {
        _applicationSettingsService = applicationSettingsService;
        _authService = authService;
    }

    public async Task SignInAsync(
        HttpContext httpContext,
        ClaimsPrincipal principal,
        CancellationToken cancellationToken = default)
    {
        var timeout = await _applicationSettingsService.GetSessionTimeoutAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var properties = new AuthenticationProperties
        {
            AllowRefresh = true,
            IssuedUtc = now,
            ExpiresUtc = now.Add(timeout)
        };

        await httpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal, properties);
    }

    public async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        var timeout = await _applicationSettingsService.GetSessionTimeoutAsync(context.HttpContext.RequestAborted);
        var now = DateTimeOffset.UtcNow;
        var issuedUtc = context.Properties.IssuedUtc;
        var expiresUtc = context.Properties.ExpiresUtc;

        if ((issuedUtc.HasValue && now - issuedUtc.Value > timeout)
            || (expiresUtc.HasValue && expiresUtc.Value <= now))
        {
            context.RejectPrincipal();
            await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }

        // The account as it is now, on every request (finding S02): no cache, so a change counts from the next request.
        if (context.Principal is { } session)
        {
            var check = await _authService.CheckSessionAsync(session, context.HttpContext.RequestAborted);
            if (check.SignOut)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }

            if (check.Fresh is { } fresh)
            {
                context.ReplacePrincipal(fresh);
                context.ShouldRenew = true;
            }
        }

        if (!expiresUtc.HasValue || expiresUtc.Value - now <= TimeSpan.FromTicks(timeout.Ticks / 2))
        {
            context.Properties.IssuedUtc = now;
            context.Properties.ExpiresUtc = now.Add(timeout);
            context.ShouldRenew = true;
        }
    }
}
