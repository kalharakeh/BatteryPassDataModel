using System.Security.Claims;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BatteryPassWeb.Tests.Ownership;

/// <summary>Renders one of the app's compiled views (without the layout), as the browser gets it, for the ownership tests.</summary>
internal static class OwnershipViews
{
    private static readonly Lazy<IServiceProvider> Services = new(() =>
    {
        var web = Path.GetDirectoryName(DppTestFiles.RepoFile("web", "BatteryPassWeb.csproj"))!;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(AboutController).Assembly.GetName().Name,
            ContentRootPath = web,
            EnvironmentName = "Development",
        });
        builder.Services.AddControllersWithViews();
        builder.Services.Configure<BatteryPassOptions>(_ => { });
        builder.Services.AddSingleton(BatteryPassWeb.Dpp.SoftwareVersionsSwitch.On);
        return builder.Build().Services;
    });

    public static async Task<string> RenderAsync(string view, object? model, ClaimsPrincipal? user = null, string path = "/")
    {
        using var scope = Services.Value.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider, User = user ?? new ClaimsPrincipal(new ClaimsIdentity()) };
        http.Request.Method = "GET";
        http.Request.Path = path;
        http.Request.Scheme = "https";
        http.Request.Host = new HostString("passport.example.test");
        var context = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var found = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>().GetView(null, view, isMainPage: false);
        Assert.True(found.Success, $"{view} wasn't found");
        var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
        var temp = new TempDataDictionary(http, new NoTempData());
        await using var writer = new StringWriter();
        await found.View.RenderAsync(new ViewContext(context, found.View, data, temp, writer, new HtmlHelperOptions()));
        return writer.ToString();
    }

    public static ClaimsPrincipal SignedIn(string role) =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.Name, "someone@example.test"), new Claim(ClaimTypes.Role, role)], "test"));

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
