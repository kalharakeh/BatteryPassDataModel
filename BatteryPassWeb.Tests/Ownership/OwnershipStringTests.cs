using System.Net;
using System.Text;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>
/// The one ownership string (decision 142, step 2): in the X-Author and X-Copyright headers of every response, in a hidden
/// comment in the layout's head and in one line of the start-up log. The headers change no body and no other header.
/// </summary>
public sealed class OwnershipStringTests
{
    [Fact]
    public void OwnershipString_ShouldNameTheOwnerTheAppAndTheYears()
    {
        Assert.Equal("Battery Pass (c) 2026 Kassem Al-Harakeh (kassem.elharakeh@gmail.com). Proprietary - all rights reserved.", BatteryPassWeb.Configuration.Ownership.Copyright);
        Assert.Equal("Kassem Al-Harakeh", BatteryPassWeb.Configuration.Ownership.Author);
        // Header values must be plain ASCII.
        Assert.All(BatteryPassWeb.Configuration.Ownership.Copyright + BatteryPassWeb.Configuration.Ownership.Author, character => Assert.InRange(character, ' ', '~'));
    }

    [Fact]
    public void ApplyHeaders_ShouldSetXAuthorAndXCopyright()
    {
        var context = new DefaultHttpContext();

        BatteryPassWeb.Configuration.Ownership.ApplyHeaders(context.Response);

        Assert.Equal("Kassem Al-Harakeh", context.Response.Headers["X-Author"].ToString());
        Assert.Equal(BatteryPassWeb.Configuration.Ownership.Copyright, context.Response.Headers["X-Copyright"].ToString());
    }

    [Fact]
    public async Task EveryResponse_ShouldCarryTheOwnershipHeaders_AndKeepItsBodyAndSecurityHeaders()
    {
        var json = Encoding.UTF8.GetBytes("{\"a\":1,\"b\":\"é\"}");
        var file = Enumerable.Range(0, 300).Select(index => (byte)index).ToArray();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        await using var app = builder.Build();
        app.UseSecurityHeaders();
        app.UseOwnershipHeaders();
        app.UseExceptionHandler(error => error.Run(context => context.Response.WriteAsync("error page")));
        app.MapGet("/data", () => Results.Bytes(json, "application/json"));
        app.MapGet("/download", () => Results.File(file, "application/octet-stream", "battery-ids.xlsx"));
        app.MapGet("/away", () => Results.Redirect("/data"));
        app.MapGet("/fails", IResult () => throw new InvalidOperationException("on purpose"));
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(address) };

            var data = await http.GetAsync("/data");
            Assert.Equal(json, await data.Content.ReadAsByteArrayAsync());
            var download = await http.GetAsync("/download");
            Assert.Equal(file, await download.Content.ReadAsByteArrayAsync());
            Assert.Equal("battery-ids.xlsx", download.Content.Headers.ContentDisposition!.FileName);
            var away = await http.GetAsync("/away");
            Assert.Equal(HttpStatusCode.Redirect, away.StatusCode);
            var fails = await http.GetAsync("/fails");
            Assert.Equal(HttpStatusCode.InternalServerError, fails.StatusCode);
            Assert.Equal("error page", await fails.Content.ReadAsStringAsync());
            var missing = await http.GetAsync("/nothing-here");
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

            foreach (var response in new[] { data, download, away, fails, missing })
            {
                Assert.Equal("Kassem Al-Harakeh", Assert.Single(response.Headers.GetValues("X-Author")));
                Assert.Equal(BatteryPassWeb.Configuration.Ownership.Copyright, Assert.Single(response.Headers.GetValues("X-Copyright")));
                Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
                Assert.Equal(SecurityHeaders.ReferrerPolicy, Assert.Single(response.Headers.GetValues("Referrer-Policy")));
                Assert.StartsWith("default-src 'self'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
            }
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public void ProgramCs_ShouldAddTheOwnershipHeadersRightAfterTheSecurityHeaders_AndLogTheStringOnceAtStart()
    {
        var program = File.ReadAllText(DppTestFiles.RepoFile("web", "Program.cs")).Replace("\r\n", "\n");

        Assert.Contains("app.UseSecurityHeaders();\napp.UseOwnershipHeaders();\n", program, StringComparison.Ordinal);
        Assert.Contains("app.Logger.LogInformation(\"{Ownership}\", BatteryPassWeb.Configuration.Ownership.Copyright);", program, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(program, @"Ownership\.Copyright"));
    }

    [Fact]
    public void Layout_ShouldHoldTheStringInAHiddenCommentInTheHead()
    {
        var layout = File.ReadAllText(DppTestFiles.RepoFile("web", "Views", "Shared", "_Layout.cshtml"));
        var head = layout[layout.IndexOf("<head>", StringComparison.Ordinal)..layout.IndexOf("</head>", StringComparison.Ordinal)];

        Assert.Contains("@Html.Raw($\"<!-- {BatteryPassWeb.Configuration.Ownership.Copyright} -->\")", head, StringComparison.Ordinal);
    }
}
