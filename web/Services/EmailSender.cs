// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using BatteryPassWeb.Configuration;
using Microsoft.Extensions.Options;

namespace BatteryPassWeb.Services;

/// <summary>
/// One e-mail with a one-time password: an invitation (decision 51) or a "Forgot password" reset. The owner's flow writes and
/// sends it; <see cref="Kind"/> tells it which text to use.
/// </summary>
public sealed record OneTimePasswordMail(string Kind, string Email, string Name, string TemporaryPassword, DateTimeOffset ValidUntil, string SignInUrl)
{
    // Original work of Kassem Al-Harakeh.
    public const string Invite = "invite";
    public const string Reset = "reset";

    /// <summary>An invitation for a guest (R13): the same one-time password, worded as access to named batteries until a date.</summary>
    public const string GuestInvite = "guest-invite";

    /// <summary>A guest invitation's last day of access; null for every other mail.</summary>
    public DateOnly? AccessUntil { get; init; }

    /// <summary>A guest invitation's batteries, by serial number; null for every other mail.</summary>
    public IReadOnlyList<string>? Batteries { get; init; }
}

/// <summary>
/// The e-mail to one admin of the receiving cluster that a hand-over waits for their answer (finding U19, decision 138,
/// point 4): <c>kind: "hand-over"</c>. It carries no password and no token: the link opens the Registry, where they sign in.
/// A hand-over doesn't expire, so the mail has no end date (the manager, 14 Dec 2026).
/// </summary>
public sealed record HandOverMail(
    string Email,
    string Name,
    string BatterySerialNumber,
    string BatteryId,
    string FromCluster,
    string ToCluster,
    DateTimeOffset AskedAt,
    string AcceptUrl)
{
    // Written by Kassem Al-Harakeh for Battery Pass.
    public const string Kind = "hand-over";
}

/// <summary>What a guest invitation says besides G5's invitation (R13): until when, and which batteries.</summary>
public sealed record GuestInvitation(DateOnly AccessUntil, IReadOnlyList<string> Batteries);

public interface IEmailSender
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    bool IsConfigured { get; }
    Task SendTemporaryPasswordAsync(string recipientEmail, string temporaryPassword, CancellationToken cancellationToken = default);

    /// <summary>The mail with what the flow needs to word it; a sender that only knows the older call sends it that way.</summary>
    Task SendOneTimePasswordAsync(OneTimePasswordMail mail, CancellationToken cancellationToken = default) =>
        SendTemporaryPasswordAsync(mail.Email, mail.TemporaryPassword, cancellationToken);

    /// <summary>The hand-over mail (finding U19); a sender that doesn't know it sends nothing. Throws when the send failed.</summary>
    Task SendHandOverAsync(HandOverMail mail, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

public sealed class PowerAutomateEmailSender : IEmailSender
{
    // Battery Pass code by Kassem Al-Harakeh - see LICENSE.
    private readonly BatteryPassOptions _options;
    private readonly HttpClient _httpClient;
    private readonly ILogger<PowerAutomateEmailSender> _logger;

    public PowerAutomateEmailSender(
        IOptions<BatteryPassOptions> options,
        HttpClient httpClient,
        ILogger<PowerAutomateEmailSender> logger)
    {
        _options = options.Value;
        _httpClient = httpClient;
        _logger = logger;
    }

    /// <summary>
    /// How long a hand-over e-mail waits for the flow (finding U19, the manager's review): the sender's request waits for
    /// it, so a slow flow ends as "couldn't be sent" instead of holding the page. 10 seconds; a test sets it shorter.
    /// </summary>
    public TimeSpan HandOverTimeout { get; init; } = TimeSpan.FromSeconds(10);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.PowerAutomateResetWebhookUrl)
        && Uri.TryCreate(_options.PowerAutomateResetWebhookUrl, UriKind.Absolute, out _);

    public Task SendTemporaryPasswordAsync(string recipientEmail, string temporaryPassword, CancellationToken cancellationToken = default) =>
        SendOneTimePasswordAsync(new OneTimePasswordMail(OneTimePasswordMail.Reset, recipientEmail, recipientEmail, temporaryPassword, DateTimeOffset.UtcNow.AddMinutes(60), SignInUrl()), cancellationToken);

    /// <summary>The site's sign-in page from APP_BASE_URL; empty when it isn't set (never from a request's own host name).</summary>
    private string SignInUrl() =>
        string.IsNullOrWhiteSpace(_options.AppBaseUrl) ? string.Empty : _options.AppBaseUrl.Trim().TrimEnd('/') + "/login";

    /// <summary>
    /// Posts the mail to the owner's Power Automate flow. The one-time password travels in the body because the flow writes
    /// the mail (accepted in G5b); it is never logged, and neither is the flow's answer, which might repeat the body.
    /// </summary>
    public async Task SendOneTimePasswordAsync(OneTimePasswordMail mail, CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
        {
            _logger.LogInformation("Temporary password email was not sent because Power Automate webhook is not configured.");
            return;
        }

        // email, temporaryPassword and appName stay exactly as before, so the owner's flow works until it is edited.
        var payload = JsonSerializer.Serialize(new
        {
            email = mail.Email,
            temporaryPassword = mail.TemporaryPassword,
            appName = string.IsNullOrWhiteSpace(_options.PasswordResetAppName)
                ? "Battery Pass"
                : _options.PasswordResetAppName,
            kind = mail.Kind,
            name = mail.Name,
            validUntil = mail.ValidUntil.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            signInUrl = string.IsNullOrWhiteSpace(mail.SignInUrl) ? SignInUrl() : mail.SignInUrl,
        });
        if (mail.Kind == OneTimePasswordMail.GuestInvite)
        {
            // R13: a guest invitation adds the last day of access and the batteries; every field above stays as it is.
            var guest = System.Text.Json.Nodes.JsonNode.Parse(payload)!.AsObject();
            guest["accessUntil"] = mail.AccessUntil?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
            guest["batteries"] = string.Join(", ", mail.Batteries ?? []);
            payload = guest.ToJsonString();
        }

        await PostAsync(payload, cancellationToken);
    }

    /// <summary>
    /// Posts the hand-over mail (finding U19) to the same flow, <c>kind: "hand-over"</c>. There is no
    /// <c>temporaryPassword</c>: a flow without the hand-over branch, whose schema asks for it, refuses the body, so no
    /// password mail with an empty password can go out; the page then says the e-mail couldn't be sent.
    /// </summary>
    public async Task SendHandOverAsync(HandOverMail mail, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(mail);
        if (!IsConfigured)
        {
            throw new InvalidOperationException("The Power Automate webhook is not configured.");
        }

        var payload = JsonSerializer.Serialize(new
        {
            email = mail.Email,
            appName = string.IsNullOrWhiteSpace(_options.PasswordResetAppName) ? "Battery Pass" : _options.PasswordResetAppName,
            kind = HandOverMail.Kind,
            name = mail.Name,
            batterySerialNumber = mail.BatterySerialNumber,
            batteryId = mail.BatteryId,
            fromCluster = mail.FromCluster,
            toCluster = mail.ToCluster,
            askedOn = mail.AskedAt.UtcDateTime.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            acceptUrl = mail.AcceptUrl,
        });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(HandOverTimeout);
        await PostAsync(payload, timeout.Token);
    }

    /// <summary>The flow's address and secret header, with the body; throws when the flow doesn't answer with success.</summary>
    private async Task PostAsync(string payload, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, _options.PowerAutomateResetWebhookUrl);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrWhiteSpace(_options.PowerAutomateResetWebhookSecret))
        {
            request.Headers.TryAddWithoutValidation("x-battery-pass-secret", _options.PowerAutomateResetWebhookSecret);
        }

        request.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning(
                "Power Automate webhook returned {StatusCode}.",
                (int)response.StatusCode);
            throw new InvalidOperationException($"Power Automate webhook failed with HTTP {(int)response.StatusCode}.");
        }
    }
}
