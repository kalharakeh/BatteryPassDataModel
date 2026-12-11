using System.Net;
using System.Text.Json;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// G5a: what the app posts to the owner's Power Automate flow. The three fields the flow reads today (email,
/// temporaryPassword, appName) stay as they are; kind, name, validUntil and signInUrl are added so the flow can word an
/// invitation. The one-time password is never written to the log, not even when the flow repeats it in an error.
/// </summary>
public sealed class OneTimePasswordMailTests
{
    private const string Secret = "Xy7!one-time-secret";

    private static (PowerAutomateEmailSender Sender, Capture Http, ListLogger Log) Start(HttpStatusCode answer = HttpStatusCode.OK, string appBaseUrl = "https://www.example.test/")
    {
        var http = new Capture(answer);
        var log = new ListLogger();
        var options = Options.Create(new BatteryPassOptions
        {
            PowerAutomateResetWebhookUrl = "http://localhost:5454/flow",
            PowerAutomateResetWebhookSecret = "the-flows-secret",
            PasswordResetAppName = "Battery Pass",
            AppBaseUrl = appBaseUrl,
        });
        return (new PowerAutomateEmailSender(options, new HttpClient(http), log), http, log);
    }

    [Fact]
    public async Task AnInvitation_ShouldCarryTheOldFieldsUnchanged_AndTheFourNewOnes()
    {
        var (sender, http, _) = Start();
        var until = new DateTimeOffset(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

        await sender.SendOneTimePasswordAsync(new OneTimePasswordMail(OneTimePasswordMail.Invite, "new.person@example.test", "New Person", Secret, until, "https://www.example.test/login"));

        using var body = JsonDocument.Parse(http.Body);
        var names = body.RootElement.EnumerateObject().Select(property => property.Name).ToArray();
        Assert.Equal(["email", "temporaryPassword", "appName", "kind", "name", "validUntil", "signInUrl"], names);
        Assert.Equal("new.person@example.test", body.RootElement.GetProperty("email").GetString());
        Assert.Equal(Secret, body.RootElement.GetProperty("temporaryPassword").GetString());
        Assert.Equal("Battery Pass", body.RootElement.GetProperty("appName").GetString());
        Assert.Equal("invite", body.RootElement.GetProperty("kind").GetString());
        Assert.Equal("New Person", body.RootElement.GetProperty("name").GetString());
        Assert.Equal("2026-12-14T09:30:00Z", body.RootElement.GetProperty("validUntil").GetString());
        Assert.Equal("https://www.example.test/login", body.RootElement.GetProperty("signInUrl").GetString());
        Assert.Equal("the-flows-secret", http.SecretHeader);
    }

    [Fact]
    public async Task TheOlderCall_ShouldSendAReset_WithTheSignInPageFromTheSiteAddress()
    {
        var (sender, http, _) = Start();

        await sender.SendTemporaryPasswordAsync("someone@example.test", Secret);

        using var body = JsonDocument.Parse(http.Body);
        Assert.Equal("reset", body.RootElement.GetProperty("kind").GetString());
        Assert.Equal("https://www.example.test/login", body.RootElement.GetProperty("signInUrl").GetString());
    }

    [Fact]
    public async Task WithoutASiteAddress_TheSignInPage_ShouldBeLeftEmpty()
    {
        var (sender, http, _) = Start(appBaseUrl: "");

        await sender.SendOneTimePasswordAsync(new OneTimePasswordMail(OneTimePasswordMail.Reset, "someone@example.test", "Someone", Secret, DateTimeOffset.UtcNow, ""));

        using var body = JsonDocument.Parse(http.Body);
        Assert.Equal(string.Empty, body.RootElement.GetProperty("signInUrl").GetString());
    }

    [Fact]
    public async Task AFlowThatAnswersWithAnError_ShouldNeverPutTheOneTimePasswordInTheLog()
    {
        var (sender, http, log) = Start(HttpStatusCode.BadRequest);
        http.EchoBody = true; // the flow's error repeats what it was sent

        await Assert.ThrowsAsync<InvalidOperationException>(() => sender.SendTemporaryPasswordAsync("someone@example.test", Secret));

        Assert.NotEmpty(log.Lines);
        Assert.All(log.Lines, line => Assert.DoesNotContain(Secret, line, StringComparison.Ordinal));
    }

    private sealed class Capture(HttpStatusCode answer) : HttpMessageHandler
    {
        public string Body { get; private set; } = string.Empty;

        public string? SecretHeader { get; private set; }

        public bool EchoBody { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            SecretHeader = request.Headers.TryGetValues("x-battery-pass-secret", out var values) ? values.Single() : null;
            return new HttpResponseMessage(answer) { Content = new StringContent(EchoBody ? Body : "{}") };
        }
    }

    private sealed class ListLogger : ILogger<PowerAutomateEmailSender>
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception) + exception);
    }
}
