using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp;
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Demo;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Dpp;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Driver;
using Xunit.Abstractions;

namespace BatteryPassWeb.Tests.Accounts;

/// <summary>
/// "Team (view only)" (decision 149): the team's pages to read, with no edit control in them, and every change refused on
/// the server. The app's own controllers, views and policies run on a test database, with a header sign-in.
/// </summary>
[Collection(MongoCollection.Name)]
public sealed class TeamViewerTests(MongoFixture mongo, ITestOutputHelper output)
{
    private const string Header = "X-Test-User";
    private const string Cluster = "cluster-test";
    private const string Viewer = "viewer@example.test";
    private const string Team = "team@example.test";
    private const string Member = "member@example.test"; // "Team member" (decision 149a), with no cluster of its own
    private const string CustomerAdmin = "customer.admin@example.test";
    private const string SecondCluster = "cluster-second";
    private const string MemberBanner = "data-view-only-banner><span class=\"bp-view-only-note ms-0 me-2\">View only</span>On the team pages you can only read.";
    private const string Password = "team-viewer-password-1";

    /// <summary>The forms a signed-in person may always send: the light or dark look, logging out and their own account.</summary>
    private static readonly string[] OwnForms = ["/theme", "/login/logout", "/account"];

    private static readonly Regex PostForm = new("<form\\b[^>]*method=\"post\"[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Action = new("action=\"([^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Opener = new("data-open-dialog=\"([^\"]+)\"", RegexOptions.Compiled);

    [Fact]
    public async Task EveryTeamPage_ShouldOpenForTheViewOnlyTeam_WithNoEditControl()
    {
        await using var site = await Site.StartAsync(mongo);
        var problems = new List<string>();
        foreach (var page in await site.TeamPagesAsync())
        {
            var answer = await site.CallAsync("GET", page, Viewer);
            if (answer.Status != HttpStatusCode.OK)
            {
                problems.Add($"GET {page}: {(int)answer.Status}");
                continue;
            }

            if (answer.Changed)
            {
                problems.Add($"GET {page}: the read changed the database");
            }

            problems.AddRange(EditControls(answer.Body).Select(control => $"GET {page}: {control}"));
            if (!answer.Body.Contains("data-view-only-banner><span class=\"bp-view-only-note ms-0 me-2\">View only</span>", StringComparison.Ordinal))
            {
                problems.Add($"GET {page}: doesn't say \"View only\"");
            }
        }

        // Turned off, not left out: the view-only team still reads every value.
        var seed = DppTestSeed.Load().Sources;
        foreach (var (page, shown) in new[]
        {
            ($"/admin/batteries/{site.PackId}", "VPC8C05-6788"), ($"/admin/batteries/{Site.DraftId}", Site.DraftSerial), ("/admin/batteries", Site.DraftSerial),
            ("/admin/families", "Test battery family"), ($"/admin/families/{seed.Model.FamilyId}", seed.Model.Name), ($"/admin/batches/{seed.Batch.Id}", seed.Model.Name),
            ("/admin/sites-and-operators", seed.Site.Name), ("/admin/clusters?tab=clusters", "Real customer"), ("/admin/clusters?tab=users", "customer.user@example.test"),
            ("/admin/clusters?tab=users", AccessControlService.TeamViewerLabel), ("/admin/battery-ids?tab=ids", "VPC-90002"), ("/admin/audit", "Viewer test change"),
        })
        {
            var body = (await site.CallAsync("GET", page, Viewer)).Body;
            if (!body.Contains(WebUtility.HtmlEncode(shown), StringComparison.Ordinal))
            {
                problems.Add($"GET {page}: \"{shown}\" isn't shown");
            }
        }

        // The control: the team gets the same pages with their edit controls, so a quiet sweep means something.
        var users = (await site.CallAsync("GET", "/admin/clusters?tab=users", Team)).Body;
        Assert.NotEmpty(EditControls(users));
        var viewerRow = (await site.CallAsync("GET", $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(Viewer)}", Team)).Body;
        Assert.Contains("<option value=\"teamViewer\" selected=\"selected\">", viewerRow, StringComparison.Ordinal); // the viewer's row keeps the role when saved
        Assert.NotEmpty(EditControls((await site.CallAsync("GET", $"/admin/batteries/{site.PackId}", Team)).Body));
        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(60)));
    }

    [Fact]
    public async Task TheTeamsPages_ShouldSayViewOnly_AndLeadToTheTeamsMenus()
    {
        await using var site = await Site.StartAsync(mongo);
        var batteries = (await site.CallAsync("GET", "/admin/batteries", Viewer)).Body;

        Assert.Contains(AccessControlService.TeamViewerLabel, batteries, StringComparison.Ordinal);
        Assert.Contains("data-view-only-note>View only</span>", batteries, StringComparison.Ordinal); // in the account menu
        Assert.DoesNotContain("@if", batteries, StringComparison.Ordinal);
        Assert.Contains("href=\"/admin/start\"", batteries, StringComparison.Ordinal);
        Assert.Contains("href=\"/registry\"", batteries, StringComparison.Ordinal);
        Assert.DoesNotContain("View only", (await site.CallAsync("GET", "/admin/batteries", Team)).Body, StringComparison.Ordinal);
        Assert.Equal("/admin/start", LoginController.StartPage(AccountRig.Person(Viewer, AccessControlService.RoleTeamViewer)));
    }

    [Fact]
    public async Task EveryChange_ShouldBeRefusedToTheViewOnlyTeam()
    {
        await using var site = await Site.StartAsync(mongo);
        var routes = site.Routes().Where(route => route.Method is not ("GET" or "HEAD")).ToList();

        // Every change of the team's and the cluster admins' controllers, found by reflection, is in the sweep.
        var guarded = typeof(DppController).Assembly.GetTypes()
            .Where(type => typeof(ControllerBase).IsAssignableFrom(type) && !type.IsAbstract)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(method => (Type: type, Method: method)))
            .Where(action => action.Method.GetCustomAttributes<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>().Any(verb => verb.HttpMethods.Any(name => name is not ("GET" or "HEAD")))
                && Policies(action.Type, action.Method).Any(policy => policy is TeamPolicies.AdminOnly or TeamPolicies.ClusterAdminOrAdmin))
            .Select(action => action.Method)
            .ToHashSet();
        Assert.True(guarded.Count > 40, $"only {guarded.Count} changes found");
        Assert.Empty(guarded.Except(routes.Select(route => route.Action)));

        var problems = new List<string>();
        foreach (var route in routes)
        {
            var answer = await site.CallAsync(route.Method, route.Path, Viewer);
            var own = OwnForms.Any(form => route.Path.StartsWith(form, StringComparison.OrdinalIgnoreCase)) || route.Path.StartsWith("/login", StringComparison.OrdinalIgnoreCase);
            if (answer.Changed && !own)
            {
                problems.Add($"{route.Method} {route.Path}: the view-only team changed the database ({(int)answer.Status})");
            }

            if (guarded.Contains(route.Action) && answer.Status != HttpStatusCode.Forbidden)
            {
                problems.Add($"{route.Method} {route.Path}: answered {(int)answer.Status}, not 403");
            }
        }

        // A view-only member who is also a cluster's admin still changes nothing there.
        await site.Clusters.UpsertClusterMembershipAsync(Viewer, Cluster, AccessControlService.RoleClusterAdmin);
        foreach (var route in site.Routes().Where(route => route.Path.StartsWith("/cluster-admin", StringComparison.OrdinalIgnoreCase)))
        {
            var answer = await site.CallAsync(route.Method, route.Path, Viewer);
            if (answer.Changed || answer.Status != HttpStatusCode.Forbidden)
            {
                problems.Add($"{route.Method} {route.Path} as a cluster admin too: {(int)answer.Status}{(answer.Changed ? ", changed the database" : string.Empty)}");
            }
        }

        Assert.Null(await site.Services.GetRequiredService<DppReaders>().EditorForAsync(await site.PrincipalAsync(Viewer)));
        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(60)));
    }

    [Fact]
    public async Task EveryTeamRead_ShouldAnswerTheViewOnlyTeam_AndChangeNothing()
    {
        await using var site = await Site.StartAsync(mongo);
        var reads = site.Routes()
            .Where(route => route.Method == "GET" && route.Action is { } action && Policies(action.DeclaringType!, action).Contains(TeamPolicies.AdminOnly))
            .ToList();
        Assert.True(reads.Count > 20, $"only {reads.Count} team reads found");

        var problems = new List<string>();
        foreach (var route in reads)
        {
            var answer = await site.CallAsync("GET", route.Path, Viewer);
            var teamOnly = Policies(route.Action!.DeclaringType!, route.Action).Contains(TeamPolicies.TeamChanges);
            if (answer.Changed)
            {
                problems.Add($"GET {route.Path}: the read changed the database");
            }

            if (teamOnly ? answer.Status != HttpStatusCode.Forbidden : answer.Status is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized || (int)answer.Status >= 500)
            {
                problems.Add($"GET {route.Path}: {(int)answer.Status}{(teamOnly ? ", not 403" : string.Empty)}");
            }
        }

        // The reads the brief names: the EU registration file, the ID export, labels and QR images.
        foreach (var file in new[] { "/admin/battery-ids/export", "/admin/battery-ids/labels", "/admin/batteries/registration-file" })
        {
            var status = (await site.CallAsync("GET", file, Viewer)).Status;
            if (status is not (HttpStatusCode.OK or HttpStatusCode.Redirect))
            {
                problems.Add($"GET {file}: {(int)status}");
            }
        }

        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(60)));
    }

    [Fact]
    public async Task ADemoAccount_ShouldNeverBeTheViewOnlyTeam()
    {
        await using var site = await Site.StartAsync(mongo);
        const string Demo = "demo.viewer@example.test";
        await site.Clusters.UpsertUserAsync(Demo, "Demo viewer", [AccessControlService.RoleTeamViewer], BCrypt.Net.BCrypt.HashPassword(Password, 4));
        await site.Database.GetCollection<BsonDocument>("users").UpdateOneAsync(
            Builders<BsonDocument>.Filter.Eq("email", Demo), Builders<BsonDocument>.Update.Set(ClusterRepository.DemoMark, true));

        Assert.False(AccessControlService.IsTeamViewer(await site.PrincipalAsync(Demo)));
        Assert.Equal(HttpStatusCode.Forbidden, (await site.CallAsync("GET", "/admin/batteries", Demo)).Status);
    }

    [Fact]
    public async Task ApiTokens_AndThePagesThatOnlyMakeSomething_ShouldBeRefused()
    {
        await using var site = await Site.StartAsync(mongo);
        foreach (var page in new[] { "/admin/clusters?tab=api-token-management", "/admin/clusters?tab=api-tokens", "/admin/batteries/new", "/admin/batteries/registry-ids", "/admin/product-data-load", "/admin/product-data-load/workbook" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await site.CallAsync("GET", page, Viewer)).Status);
            Assert.Equal(HttpStatusCode.OK, (await site.CallAsync("GET", page, Team)).Status);
        }

        foreach (var page in new[] { "/admin/clusters?tab=clusters", "/admin/clusters?tab=users" })
        {
            var body = (await site.CallAsync("GET", page, Viewer)).Body;
            Assert.DoesNotContain("<span class=\"bp-row-label\">API tokens</span>", body, StringComparison.Ordinal); // no count of a cluster's tokens
            Assert.DoesNotContain("api-token-management", body, StringComparison.Ordinal);
            Assert.DoesNotContain("/admin/api/tokens", body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task ThePassport_ShouldShowTheViewOnlyTeamItsRestrictedParts_AndLogTheRead()
    {
        await using var site = await Site.StartAsync(mongo);
        var detail = await site.CallAsync("GET", site.DetailPage, Viewer);

        Assert.Equal(HttpStatusCode.OK, detail.Status);
        Assert.Contains(Padlock, detail.Body, StringComparison.Ordinal);
        Assert.Contains("id=\"tab-live\"", detail.Body, StringComparison.Ordinal);
        var logged = await site.Database.GetCollection<BsonDocument>(RestrictedReads.Collection).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.Contains(logged, entry => entry.ToJson().Contains(Viewer, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task About_ShouldSayTheViewOnlyTeamSeesEverything_AndChangesNothing()
    {
        await using var site = await Site.StartAsync(mongo);
        var about = (await site.CallAsync("GET", "/about", Viewer)).Body;

        Assert.Contains("See everything the Scania team sees", about, StringComparison.Ordinal);
        Assert.Contains("change anything.", about, StringComparison.Ordinal);
        Assert.DoesNotContain("Create batteries and publish", about, StringComparison.Ordinal);
        Assert.Contains("Create batteries and publish", (await site.CallAsync("GET", "/about", Team)).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnlyTheTeam_ShouldGiveTheRole()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        const string Someone = "someone@example.test";
        await rig.AccountAsync(Someone, "Someone", AccessControlService.RoleNormalUser, "north", AccessControlService.RoleNormalUser, createdIn: "north");

        // A customer admin's form has no access across the app: asking for the role gives nothing.
        await AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin),
            ("email", Someone), ("name", "Someone"), ("clusterId", "north"), ("role", AccessControlService.RoleTeamViewer), ("systemRole", AccessControlService.RoleTeamViewer))
            .SaveUser(CancellationToken.None);
        Assert.DoesNotContain(AccessControlService.RoleTeamViewer, await rig.RolesOfAsync(Someone));

        // The team's Users tab gives it, and keeps it apart from the old "viewer" value.
        await AccountRig.Form(rig.TeamMember(), ("email", Someone), ("name", "Someone"), ("change", "access"), ("systemRole", AccessControlService.RoleTeamViewer)).SaveUser(CancellationToken.None);
        Assert.Equal([AccessControlService.RoleTeamViewer], await rig.RolesOfAsync(Someone));
        Assert.True(AccessControlService.IsAppWideRole(AccessControlService.RoleTeamViewer));
        Assert.Equal(AccessControlService.TeamViewerLabel, AccessControlService.DisplayRoleLabel(AccessControlService.RoleTeamViewer));
        Assert.Equal("Customer user", AccessControlService.DisplayRoleLabel("viewer"));

        // Once it has the role, the customer admin can no longer change the account.
        var rights = await rig.Access.RightsOverAccountAsync(AccountRig.Person(AccountRig.NorthAdmin, AccessControlService.RoleNormalUser, AccessControlService.RoleClusterAdmin), Someone);
        Assert.False(rights.MayChangeNameAndPassword);
    }

    // "Team member" (decision 149a): the team's pages to read, and a customer admin of every customer.

    [Fact]
    public async Task TheTeamsPages_ShouldBeViewOnlyForATeamMember_WithItsOwnBanner()
    {
        await using var site = await Site.StartAsync(mongo);
        var problems = new List<string>();
        foreach (var page in await site.TeamPagesAsync())
        {
            var answer = await site.CallAsync("GET", page, Member);
            if (answer.Status != HttpStatusCode.OK || answer.Changed)
            {
                problems.Add($"GET {page}: {(int)answer.Status}{(answer.Changed ? ", changed the database" : string.Empty)}");
                continue;
            }

            problems.AddRange(EditControls(answer.Body, customerAdminLinks: true).Select(control => $"GET {page}: {control}"));
            if (!answer.Body.Contains(MemberBanner, StringComparison.Ordinal) || !answer.Body.Contains("href=\"/cluster-admin\">customer admin pages</a>", StringComparison.Ordinal))
            {
                problems.Add($"GET {page}: no team member's banner with its link");
            }
        }

        // The top bar leads to the customer admins' pages, and the login lands on To do.
        var batteries = (await site.CallAsync("GET", "/admin/batteries", Member)).Body;
        Assert.Contains("href=\"/cluster-admin\"", batteries, StringComparison.Ordinal);
        Assert.Contains(AccessControlService.TeamMemberLabel, batteries, StringComparison.Ordinal);
        Assert.Equal("/admin/start", LoginController.StartPage(AccountRig.Person(Member, AccessControlService.RoleTeamMember)));
        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(60)));
    }

    [Fact]
    public async Task ATeamMember_ShouldChangeNothingOnTheTeamsPages_AndActForEveryCustomer()
    {
        await using var site = await Site.StartAsync(mongo);
        var problems = new List<string>();
        var routes = site.Routes().Where(route => route.Method is not ("GET" or "HEAD") && route.Action is not null).ToList();
        var team = routes.Where(route => Policies(route.Action!.DeclaringType!, route.Action!).Any(policy => policy is TeamPolicies.AdminOnly or TeamPolicies.TeamChanges)).ToList();
        Assert.True(team.Count > 30, $"only {team.Count} team changes found");
        foreach (var route in team)
        {
            var answer = await site.CallAsync(route.Method, route.Path, Member);
            if (answer.Status != HttpStatusCode.Forbidden || answer.Changed)
            {
                problems.Add($"{route.Method} {route.Path}: {(int)answer.Status}{(answer.Changed ? ", changed the database" : string.Empty)}");
            }
        }

        // The customer admins' pages open for it, as they do for a cluster admin, with their forms live and no banner.
        foreach (var page in new[] { "/cluster-admin/batteries", "/cluster-admin/users", "/cluster-admin/api-tokens", $"/cluster-admin/batteries/{site.PackId}" })
        {
            var answer = await site.CallAsync("GET", page, Member);
            if (answer.Status != HttpStatusCode.OK || answer.Body.Contains("data-view-only-banner", StringComparison.Ordinal) || !PostForm.IsMatch(answer.Body))
            {
                problems.Add($"GET {page}: {(int)answer.Status}, not a customer admin's live page");
            }
        }

        var customerChanges = routes.Where(route => Policies(route.Action!.DeclaringType!, route.Action!).Contains(TeamPolicies.ClusterAdminOrAdmin)).ToList();
        Assert.True(customerChanges.Count > 10, $"only {customerChanges.Count} customer admin changes found");
        foreach (var route in customerChanges)
        {
            var answer = await site.CallAsync(route.Method, route.Path, Member);
            if (answer.Status == HttpStatusCode.Forbidden)
            {
                problems.Add($"{route.Method} {route.Path}: refused to the team member");
            }
        }

        // A real change in each customer, though the member belongs to neither: a new customer admin, in the audit under its name.
        foreach (var (cluster, email) in new[] { (Cluster, "first.new@example.test"), (SecondCluster, "second.new@example.test") })
        {
            await site.CallAsync("POST", "/cluster-admin/users/save", Member, new Dictionary<string, string>
            {
                ["email"] = email, ["name"] = "New person", ["clusterId"] = cluster, ["role"] = AccessControlService.RoleClusterAdmin,
            });
            var memberships = await site.Clusters.GetClusterMembershipsForUserAsync(email);
            if (!memberships.Any(membership => BsonHelpers.GetString(membership, "clusterId") == cluster && BsonHelpers.GetString(membership, "role") == AccessControlService.RoleClusterAdmin))
            {
                problems.Add($"no customer admin made in {cluster}");
            }

            Assert.DoesNotContain(await site.Clusters.GetUserByEmailAsync(email) is { } made ? AccessControlService.RolesOf(made) : [], AccessControlService.IsTeamRole);
        }

        var audit = await site.Database.GetCollection<BsonDocument>("applicationAuditEvents").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.Contains(audit, entry => entry.ToJson().Contains("second.new@example.test", StringComparison.Ordinal) && entry.ToJson().Contains(Member, StringComparison.Ordinal));
        var sender = await site.Services.GetRequiredService<DppReaders>().EditorForAsync(await site.PrincipalAsync(Member));
        Assert.Equal(BatteryPassWeb.Dpp.Editing.SenderKind.ClusterAdmin, sender!.Kind);
        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(60)));
    }

    [Fact]
    public async Task TheCustomerAdminPages_ShouldKeepATeamMemberOnThem()
    {
        await using var site = await Site.StartAsync(mongo);
        var pages = site.Routes()
            .Where(route => route.Method == "GET" && route.Path.StartsWith("/cluster-admin", StringComparison.Ordinal))
            .Select(route => route.Path)
            .Append($"/cluster-admin/users?openUser={Uri.EscapeDataString("customer.user@example.test")}")
            .Distinct()
            .ToList();
        var problems = new List<string>();
        var batteryLinks = 0;
        foreach (var page in pages)
        {
            var answer = await site.CallAsync("GET", page, Member);
            if (answer.Status != HttpStatusCode.OK)
            {
                continue; // a redirect, or a page about a record the test didn't make
            }

            // Decision 149a: what the member does here it does as a customer admin, on these pages: no link in the page's
            // main part leads to the team's twin of a customer admin's page, which it only reads.
            var main = answer.Body[answer.Body.IndexOf("<main", StringComparison.Ordinal)..answer.Body.IndexOf("</main>", StringComparison.Ordinal)];
            foreach (Match link in Regex.Matches(main, "href=\"(/admin/[^\"]*)\""))
            {
                problems.Add($"GET {page}: a link to the team's {WebUtility.HtmlDecode(link.Groups[1].Value)}");
            }

            batteryLinks += Regex.Matches(main, $"href=\"/cluster-admin/batteries/{Regex.Escape(site.PackId)}\"").Count;
        }

        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(60)));
        Assert.True(batteryLinks > 0, "no row opens the customer admin's battery page");
    }

    [Fact]
    public async Task ATeamAccount_ShouldBeOutOfReachOfCustomerAdmins_AndTeamMembers()
    {
        await using var site = await Site.StartAsync(mongo);
        const string OtherMember = "other.member@example.test";
        await site.Clusters.UpsertUserAsync(OtherMember, "Other member", [AccessControlService.RoleTeamMember], BCrypt.Net.BCrypt.HashPassword(Password, 4));
        foreach (var target in new[] { Team, OtherMember, Viewer })
        {
            await site.Clusters.UpsertClusterMembershipAsync(target, Cluster, AccessControlService.RoleNormalUser);
        }

        var problems = new List<string>();
        foreach (var actor in new[] { CustomerAdmin, Member })
        {
            foreach (var target in new[] { Team, OtherMember, Viewer })
            {
                foreach (var (path, form) in new (string, Dictionary<string, string>)[]
                {
                    ("/cluster-admin/users/save", new() { ["email"] = target, ["change"] = "name", ["name"] = "Renamed" }),
                    ("/cluster-admin/users/save", new() { ["email"] = target, ["change"] = "password", ["password"] = "A-new-password-1" }),
                    ("/cluster-admin/users/save", new() { ["email"] = target, ["change"] = "password", ["make"] = "1" }),
                    ("/cluster-admin/users/save", new() { ["email"] = target, ["clusterId"] = Cluster, ["role"] = AccessControlService.RoleClusterAdmin }),
                    ("/cluster-admin/users/save", new() { ["email"] = target, ["clusterId"] = SecondCluster, ["role"] = AccessControlService.RoleNormalUser, ["systemRole"] = AccessControlService.RoleTeamMember }),
                    ("/cluster-admin/users/delete-membership", new() { ["email"] = target, ["clusterId"] = Cluster }),
                    ("/cluster-admin/users/send-invitation", new() { ["email"] = target }),
                })
                {
                    var answer = await site.CallAsync("POST", path, actor, form);
                    if (answer.Changed)
                    {
                        problems.Add($"{actor} changed {target} with {path} {string.Join(",", form.Keys)}");
                    }
                }
            }

            // The Users page says a team account is the team's, not which team role it has.
            var page = (await site.CallAsync("GET", $"/cluster-admin/users?openUser={Uri.EscapeDataString(OtherMember)}", actor)).Body;
            var users = page[page.IndexOf("<main", StringComparison.Ordinal)..page.IndexOf("</main>", StringComparison.Ordinal)]; // not the account menu's own role
            Assert.Contains("Scania team", users, StringComparison.Ordinal);
            foreach (var label in new[] { AccessControlService.TeamAdminLabel, AccessControlService.TeamMemberLabel, AccessControlService.TeamViewerLabel })
            {
                Assert.DoesNotContain($">{label}<", users, StringComparison.Ordinal);
            }
        }

        // No form of a customer admin's makes anyone a team member; a new customer user stays a customer user.
        await site.CallAsync("POST", "/cluster-admin/users/save", Member, new Dictionary<string, string>
        {
            ["email"] = "plain.new@example.test", ["name"] = "Plain", ["clusterId"] = SecondCluster, ["role"] = AccessControlService.RoleNormalUser,
            ["systemRole"] = AccessControlService.RoleTeamMember, ["roles"] = AccessControlService.RoleAdmin,
        });
        Assert.DoesNotContain(AccessControlService.RolesOf(await site.Clusters.GetUserByEmailAsync("plain.new@example.test")), AccessControlService.IsTeamRole);
        foreach (var problem in problems)
        {
            output.WriteLine(problem);
        }

        Assert.True(problems.Count == 0, $"{problems.Count} problems:\n" + string.Join("\n", problems.Take(60)));
    }

    [Fact]
    public async Task ATeamMember_ShouldReadEveryPart_AndBeNamedOnTheTeamsUsersTab()
    {
        await using var site = await Site.StartAsync(mongo);
        var detail = await site.CallAsync("GET", site.DetailPage, Member);
        Assert.Equal(HttpStatusCode.OK, detail.Status);
        Assert.Contains(Padlock, detail.Body, StringComparison.Ordinal);
        var logged = await site.Database.GetCollection<BsonDocument>("restrictedReads").Find(FilterDefinition<BsonDocument>.Empty).ToListAsync();
        Assert.Contains(logged, entry => entry.ToJson().Contains(Member, StringComparison.OrdinalIgnoreCase));

        var about = (await site.CallAsync("GET", "/about", Member)).Body;
        Assert.Contains(WebUtility.HtmlEncode(AboutReader.TeamMemberSentence), about, StringComparison.Ordinal);
        Assert.Contains("the Scania team admin", (await site.CallAsync("GET", "/about", Team)).Body, StringComparison.Ordinal);

        // The team admin's Users tab keeps each team role when a row is saved.
        foreach (var (email, value) in new[] { (Member, AccessControlService.RoleTeamMember), (Team, AccessControlService.RoleAdmin), (Viewer, AccessControlService.RoleTeamViewer) })
        {
            var row = (await site.CallAsync("GET", $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(email)}", Team)).Body;
            Assert.Contains($"<option value=\"{value}\" selected=\"selected\">", row, StringComparison.Ordinal);
        }

        Assert.Equal(AccessControlService.TeamAdminLabel, AccessControlService.DisplayRoleLabel(AccessControlService.RoleAdmin));
        Assert.Equal(AccessControlService.TeamMemberLabel, AccessControlService.DisplayRoleLabel(AccessControlService.RoleTeamMember));
    }

    [Fact]
    public async Task OnlyTheTeamAdmin_ShouldMakeATeamMember()
    {
        using var rig = await AccountRig.StartAsync(mongo);
        const string Someone = "someone.member@example.test";
        await rig.AccountAsync(Someone, "Someone", AccessControlService.RoleNormalUser, "north", AccessControlService.RoleNormalUser, createdIn: "north");
        await AccountRig.Form(rig.ClusterAdmin(AccountRig.NorthAdmin),
            ("email", Someone), ("name", "Someone"), ("clusterId", "north"), ("role", AccessControlService.RoleTeamMember), ("systemRole", AccessControlService.RoleTeamMember))
            .SaveUser(CancellationToken.None);
        Assert.DoesNotContain(AccessControlService.RoleTeamMember, await rig.RolesOfAsync(Someone));

        await AccountRig.Form(rig.TeamMember(), ("email", Someone), ("name", "Someone"), ("change", "access"), ("systemRole", AccessControlService.RoleTeamMember)).SaveUser(CancellationToken.None);
        Assert.Equal([AccessControlService.RoleTeamMember], await rig.RolesOfAsync(Someone));

        // Now a team account: the customer's admin changes nothing on it, not even its clusters.
        var rights = await rig.Access.RightsOverAccountAsync(AccountRig.Person(AccountRig.NorthAdmin, AccessControlService.RoleNormalUser, AccessControlService.RoleClusterAdmin), Someone);
        Assert.NotNull(rights.Refusal);
        Assert.False(AccessControlService.IsTeamMember(AccountRig.Person(Someone, AccessControlService.RoleTeamMember, AccessControlService.RoleTeamViewer))); // the stricter role wins
    }

    private static readonly Regex Control = new("<form\\b[^>]*>|</form>|<(input|select|textarea|button)\\b[^>]*>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The edit controls in a page: forms that send a change, and buttons that open a dialog the page doesn't have.</summary>
    private static IEnumerable<string> EditControls(string html, bool customerAdminLinks = false)
    {
        foreach (Match form in PostForm.Matches(html))
        {
            var action = Action.Match(form.Value) is { Success: true } found ? WebUtility.HtmlDecode(found.Groups[1].Value) : "(this page)";
            if (!OwnForms.Any(own => action.StartsWith(own, StringComparison.OrdinalIgnoreCase)))
            {
                yield return $"a form that sends a change to {action}";
            }
        }

        foreach (var dialog in Opener.Matches(html).Select(match => match.Groups[1].Value).Distinct(StringComparer.Ordinal))
        {
            yield return $"a button that opens \"{dialog}\"";
        }

        // A file field or a second address to send to, anywhere.
        foreach (Match tag in Regex.Matches(html, "<input\\b[^>]*type=\"file\"[^>]*>|\\bformaction=", RegexOptions.IgnoreCase))
        {
            yield return $"an edit field: {tag.Value}";
        }

        // In the page's main part: no field anyone can type in, choose or send, outside the search and filter forms (GET) and the
        // person's own forms. A field of a kept form is there, disabled, with its value; its buttons are left out.
        var start = html.IndexOf("<main", StringComparison.Ordinal);
        var end = html.IndexOf("</main>", StringComparison.Ordinal);
        if (start < 0 || end < start)
        {
            yield return "no main part";
            yield break;
        }

        var free = false; // inside a GET form or one of the person's own forms
        foreach (Match tag in Control.Matches(html[start..end]))
        {
            var element = tag.Value;
            if (element.StartsWith("</form", StringComparison.OrdinalIgnoreCase))
            {
                free = false;
                continue;
            }

            if (element.StartsWith("<form", StringComparison.OrdinalIgnoreCase))
            {
                var action = Action.Match(element) is { Success: true } found ? WebUtility.HtmlDecode(found.Groups[1].Value) : string.Empty;
                free = !Regex.IsMatch(element, "\\bmethod=\"post\"", RegexOptions.IgnoreCase) && !element.Contains(ViewOnlyPages.Mark, StringComparison.Ordinal)
                    || OwnForms.Any(own => action.StartsWith(own, StringComparison.OrdinalIgnoreCase));
                continue;
            }

            var type = Regex.Match(element, "\\btype=\"([^\"]*)\"", RegexOptions.IgnoreCase) is { Success: true } typed ? typed.Groups[1].Value.ToLowerInvariant() : null;
            var isButton = element.StartsWith("<button", StringComparison.OrdinalIgnoreCase);
            if (free || type == "hidden" || Regex.IsMatch(element, "\\sdisabled(=|\\s|>|/)", RegexOptions.IgnoreCase)
                || (isButton && type is "button" or "reset") || element.Contains("data-editor-search-input", StringComparison.Ordinal))
            {
                continue;
            }

            yield return isButton || type is "submit" or "image" ? $"a button that sends: {element}" : $"a field that can be changed: {element}";
        }

        foreach (var link in new[] { "/admin/batteries/new", "/admin/product-data-load", "/admin/batteries/registry-ids", "/admin/clusters?tab=api-token", "/cluster-admin", "/help/samples/" }
            .Where(link => !(customerAdminLinks && link == "/cluster-admin")))
        {
            if (html.Contains($"href=\"{link}", StringComparison.Ordinal))
            {
                yield return $"a link to {link}";
            }
        }
    }

    private static IEnumerable<string> Policies(Type type, MethodInfo method) =>
        type.GetCustomAttributes<AuthorizeAttribute>(true).Concat(method.GetCustomAttributes<AuthorizeAttribute>(true))
            .Select(attribute => attribute.Policy ?? string.Empty)
            .Where(_ => method.GetCustomAttribute<AllowAnonymousAttribute>() is null);

    /// <summary>The padlock on a restricted tab of the detail page (_PassportTabs): there only for restricted data.</summary>
    private const string Padlock = "M5.5 7V5.5a2.5 2.5 0 0 1 5 0V7";

    private sealed record Answer(HttpStatusCode Status, string Body, bool Changed);

    private sealed record Route(string Method, string Path, MethodInfo? Action);

    /// <summary>The app on a test database: a cluster, a published battery with its family, model, batch and site, an ID release, the team and a view-only member.</summary>
    private sealed class Site(WebApplication app, IMongoDatabase database, HttpClient http, BatteryPack pack, string detail, string releaseId) : IAsyncDisposable
    {
        public const string DraftId = "pack-viewer-draft";

        public const string DraftSerial = "VPC8C05-6799";

        public IServiceProvider Services => app.Services;

        public IMongoDatabase Database => database;

        public ClusterRepository Clusters => Services.GetRequiredService<ClusterRepository>();

        public string PackId => pack.Id;

        public string DetailPage => detail;

        public static async Task<Site> StartAsync(MongoFixture mongo)
        {
            var context = mongo.NewContext();
            var store = new DppStore(context);
            await store.EnsureIndexesAsync();
            var seed = DppTestSeed.Load();
            await store.InsertAsync(new BatteryFamily { Id = seed.Sources.Model.FamilyId, Name = "Test battery family" });
            await store.InsertAsync(seed.Sources.Model);
            await store.InsertAsync(seed.Sources.Site);
            await store.InsertAsync(seed.Sources.Batch);
            await store.InsertAsync(seed.Sources.Operator);
            await store.InsertAsync(seed.Sources.Version!);
            await store.InsertAsync(seed.Sources.Pack);
            var second = DppTestSeed.Load().Sources.Pack;
            var draft = new BatteryPack { Id = DraftId, BatchId = second.BatchId, OperatorId = second.OperatorId, Values = second.Values, SoftwareVersionId = second.SoftwareVersionId };
            draft.Values["batterySerialNumber"] = new BatteryPassWeb.Dpp.Values.AttributeValue { Value = System.Text.Json.Nodes.JsonValue.Create(DraftSerial), GeneratedAtUtc = DateTime.UtcNow, Source = "team" };
            draft.Values["uniqueProductIdentifier"] = new BatteryPassWeb.Dpp.Values.AttributeValue { Value = System.Text.Json.Nodes.JsonValue.Create("urn:test:viewer-draft"), GeneratedAtUtc = DateTime.UtcNow, Source = "team" };
            await store.InsertAsync(draft);
            var app = Build(context);
            await app.StartAsync();
            var services = app.Services;
            var clusters = services.GetRequiredService<ClusterRepository>();
            await clusters.UpsertClusterAsync(Cluster, "Real customer");
            await clusters.AuthoriseAsync(Cluster);
            var pack = seed.Sources.Pack;
            await store.SetPackClusterAsync(pack.Id, Cluster);
            Assert.Null((await services.GetRequiredService<PublicationService>().PublishAsync(PublicationTesting.Team, pack.Id)).Problem);
            await clusters.UpsertUserAsync(Team, "Team", [AccessControlService.RoleAdmin], BCrypt.Net.BCrypt.HashPassword(Password, 4));
            await clusters.UpsertUserAsync(Viewer, "Viewer", [AccessControlService.RoleTeamViewer], BCrypt.Net.BCrypt.HashPassword(Password, 4));
            await clusters.UpsertUserAsync("customer.user@example.test", "Customer User", [AccessControlService.RoleNormalUser], BCrypt.Net.BCrypt.HashPassword(Password, 4));
            await clusters.UpsertClusterAsync(SecondCluster, "Second customer");
            await clusters.AuthoriseAsync(SecondCluster);
            await clusters.UpsertUserAsync(Member, "Member", [AccessControlService.RoleTeamMember], BCrypt.Net.BCrypt.HashPassword(Password, 4));
            await clusters.UpsertUserAsync(CustomerAdmin, "Customer Admin", [AccessControlService.RoleNormalUser], BCrypt.Net.BCrypt.HashPassword(Password, 4));
            await clusters.UpsertClusterMembershipAsync(CustomerAdmin, Cluster, AccessControlService.RoleClusterAdmin);
            await clusters.UpsertClusterMembershipAsync("customer.user@example.test", Cluster, AccessControlService.RoleNormalUser);
            var release = await services.GetRequiredService<BatteryIdPool>().ReleaseAsync(Team, new ReleaseRequest("PO 1", seed.Sources.Model.Id, [new IdRange("VPC-90001", "VPC-90003", "3")], null));
            Assert.True(release.ReleaseId is not null, $"no ID release: {release.Problem} {string.Join("; ", release.Problems)}");
            await services.GetRequiredService<ApplicationAuditService>().AppendApplicationAuditEventAsync("test", Team, "admin", "admin-ui", "Viewer test change", new BsonDocument());
            var detail = "/dpp/" + Uri.EscapeDataString((await store.GetActiveVersionAsync(pack.Id))!.DigitalProductPassportId) + "/detail";
            var address = services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(60) };
            return new Site(app, context.Database!, http, pack, detail, release.ReleaseId ?? string.Empty);
        }

        public async Task<ClaimsPrincipal> PrincipalAsync(string email) =>
            new(new ClaimsIdentity((await Services.GetRequiredService<AuthService>().CreatePrincipalForUserAsync(email))!.Claims, "test"));

        /// <summary>The team's pages to read, each with the records the test made.</summary>
        public Task<IReadOnlyList<string>> TeamPagesAsync()
        {
            var seed = DppTestSeed.Load().Sources;
            return Task.FromResult<IReadOnlyList<string>>(
            [
                "/admin/start", "/admin/batteries", $"/admin/batteries/{pack.Id}", $"/admin/batteries/{pack.Id}?section=registry", $"/admin/batteries/{DraftId}",
                "/admin/battery-ids", "/admin/battery-ids?tab=ids", "/admin/battery-ids?tab=new", $"/admin/battery-ids/releases/{releaseId}",
                "/admin/families", $"/admin/families/{seed.Model.FamilyId}", $"/admin/batches/{seed.Batch.Id}",
                "/admin/sites-and-operators", "/admin/clusters?tab=clusters", "/admin/clusters?tab=users", $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString("customer.user@example.test")}", $"/admin/clusters?tab=users&openUser={Uri.EscapeDataString(Viewer)}",
                "/admin/audit", $"/admin/audit?q={pack.Id}", "/admin/leftover-files", "/registry", "/help", "/about", "/account", detail,
            ]);
        }

        /// <summary>Every route of the app, with values the test made for its parts.</summary>
        public IEnumerable<Route> Routes() =>
            ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints).OfType<RouteEndpoint>()
                .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                    .Select(method => new Route(method, PathOf(endpoint.RoutePattern), endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.MethodInfo)))
                .DistinctBy(route => (route.Method, route.Path))
                .OrderBy(route => route.Path, StringComparer.Ordinal);

        private string PathOf(RoutePattern pattern)
        {
            var path = new StringBuilder();
            foreach (var segment in pattern.PathSegments)
            {
                path.Append('/');
                foreach (var part in segment.Parts)
                {
                    path.Append(part switch
                    {
                        RoutePatternLiteralPart literal => literal.Content,
                        RoutePatternParameterPart parameter => Uri.EscapeDataString(ValueFor(parameter.Name)),
                        RoutePatternSeparatorPart separator => separator.Content,
                        _ => string.Empty,
                    });
                }
            }

            return path.Length == 0 ? "/" : path.ToString();
        }

        /// <summary>A record the test made for a route's part, by the part's name.</summary>
        private string ValueFor(string name)
        {
            var seed = DppTestSeed.Load().Sources;
            return name.ToLowerInvariant() switch
            {
                var cluster when cluster.Contains("cluster", StringComparison.Ordinal) => Cluster,
                "releaseid" => releaseId,
                "familyid" => seed.Model.FamilyId,
                "modelid" => seed.Model.Id,
                "batchid" => seed.Batch.Id,
                "siteid" => seed.Site.Id,
                "operatorid" => seed.Operator.Id,
                "version" => "1",
                "section" or "sectionname" or "property" => "circularity",
                _ => pack.Id,
            };
        }

        public async Task<Answer> CallAsync(string method, string url, string email, IReadOnlyDictionary<string, string>? form = null)
        {
            var before = await SnapshotAsync(database);
            using var request = new HttpRequestMessage(new HttpMethod(method), url);
            request.Headers.Add(Header, email);
            if (form is not null)
            {
                request.Content = new FormUrlEncodedContent(form);
            }
            else if (method is not ("GET" or "HEAD"))
            {
                request.Content = url.StartsWith("/api/", StringComparison.OrdinalIgnoreCase)
                    ? new StringContent($"{{\"clusterId\":\"{Cluster}\"}}", Encoding.UTF8, "application/json")
                    : new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["packId"] = pack.Id, ["clusterId"] = Cluster, ["toClusterId"] = Cluster, ["accept"] = "true", ["confirm"] = "true",
                        ["name"] = "Changed", ["email"] = "customer.user@example.test", ["role"] = "clusterAdmin", ["systemRole"] = "admin",
                        ["password"] = Password, ["passwordConfirmation"] = Password, ["reason"] = "A reason", ["note"] = "A note", ["text"] = "Text",
                        ["confirmId"] = pack.Id, ["status"] = "repaired", ["what"] = "repaired", ["minutes"] = "60", ["isActive"] = "false",
                    });
            }

            using var response = await http.SendAsync(request);
            var text = await response.Content.ReadAsStringAsync();
            return new Answer(response.StatusCode, text, await SnapshotAsync(database) != before);
        }

        public async ValueTask DisposeAsync()
        {
            http.Dispose();
            await app.StopAsync();
            await app.DisposeAsync();
        }

        /// <summary>A fingerprint of everything stored but the logs (the audit log, the restricted reads, the sign-in counts).</summary>
        private static async Task<string> SnapshotAsync(IMongoDatabase database)
        {
            var text = new StringBuilder();
            foreach (var name in (await (await database.ListCollectionNamesAsync()).ToListAsync()).Order(StringComparer.Ordinal))
            {
                if (name.Contains("audit", StringComparison.OrdinalIgnoreCase) || name == RestrictedReads.Collection || name.Contains("session", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var record in await database.GetCollection<BsonDocument>(name).Find(FilterDefinition<BsonDocument>.Empty).ToListAsync())
                {
                    text.Append(name).Append(record.ToJson());
                }
            }

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        }

        /// <summary>The app's controllers, views and policies on the test database, with a header sign-in and no antiforgery check.</summary>
        private static WebApplication Build(MongoContext context)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(DppController).Assembly.GetName().Name,
                ContentRootPath = System.IO.Path.GetDirectoryName(DppTestFiles.RepoFile("web", "Program.cs")),
                EnvironmentName = Environments.Development,
            });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Configuration["DPP_PASSPORT_CHECK"] = "off";
            builder.Logging.ClearProviders();
            var options = new BatteryPassOptions { AppBaseUrl = DocumentTesting.BaseUrl, DemoAdminEmail = string.Empty, ExternalApiEncryptionKey = "viewer-test-key-for-the-token-hashes-000" };
            BatteryPassWeb.Tests.Demo.DemoRig.WithDunsIds(options); // the battery ID settings, for an ID release
            var services = builder.Services;
            services.AddSingleton(Options.Create(options));
            services.AddSingleton(context);
            services.AddSingleton(DemoDataSwitch.On);
            services.AddSingleton(SigningTesting.Keys);
            services.AddSingleton<ClusterRepository>();
            services.AddSingleton<ApplicationAuditService>();
            services.AddSingleton<ApplicationSettingsService>();
            services.AddSingleton<AuthenticationSessionService>();
            services.AddSingleton<AccessControlService>();
            services.AddSingleton<PassportQrCodeService>();
            services.AddSingleton<AuthService>();
            services.AddSingleton(new ExternalApiSecurityService(options.ExternalApiEncryptionKey));
            services.AddSingleton<ExternalApiRepository>();
            services.AddDpp();
            services.AddSingleton<DemoDataService>();
            services.AddControllersWithViews().AddApplicationPart(typeof(DppController).Assembly);
            services.Replace(ServiceDescriptor.Singleton<IAntiforgery, NoAntiforgery>());
            services.AddAuthentication(HeaderAuthentication.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>(HeaderAuthentication.SchemeName, _ => { })
                .AddCookie();
            services.AddAuthorization(TeamPolicies.Add); // the app's own policies
            services.AddRateLimiter(_ => { });

            var app = builder.Build();
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();
            return app;
        }
    }

    /// <summary>Signs in the account the request names, as the app's sign-in would make it.</summary>
    private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, AuthService auth)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "Header";

        protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var email = Request.Headers[Header].ToString();
            if (email.Length == 0)
            {
                return AuthenticateResult.NoResult();
            }

            var principal = await auth.CreatePrincipalForUserAsync(email);
            return principal is null
                ? AuthenticateResult.Fail("no such account")
                : AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(principal.Claims, SchemeName)), SchemeName));
        }
    }

    private sealed class NoAntiforgery : IAntiforgery
    {
        private static readonly AntiforgeryTokenSet Tokens = new("viewer", "viewer", "__RequestVerificationToken", "RequestVerificationToken");

        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => Tokens;

        public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => Tokens;

        public Task<bool> IsRequestValidAsync(HttpContext httpContext) => Task.FromResult(true);

        public Task ValidateRequestAsync(HttpContext httpContext) => Task.CompletedTask;

        public void SetCookieTokenAndHeader(HttpContext httpContext)
        {
        }
    }
}
