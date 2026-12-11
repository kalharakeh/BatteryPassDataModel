using BatteryPassWeb.Configuration;
using BatteryPassWeb.Controllers;
using BatteryPassWeb.Dpp;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Services;
using BatteryPassWeb.Tests.Loading;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace BatteryPassWeb.Tests.Dpp;

/// <summary>
/// Package SVS (decision 127): the team's services as the app builds them with DPP_SOFTWARE_VERSIONS off (or on), around
/// a publication rig. The other test helpers build them without the setting, which is SV1 as it is (on).
/// </summary>
internal static class SoftwareVersionsHiddenTesting
{
    public const string Who = "team@example.com";

    public static RecordEditor Editor(PublicationRig rig, SoftwareVersionsSwitch? position = null) =>
        new(AttributeFormsTests.Forms, rig.Pipeline, rig.Store, new DocumentStore(rig.Context), rig.Publication, DocumentTesting.Links, position ?? SoftwareVersionsSwitch.Off, rig.Clock);

    public static ProductDataPages Pages(PublicationRig rig, SoftwareVersionsSwitch? position = null) => new(
        rig.Store,
        Editor(rig, position),
        new DocumentStore(rig.Context),
        new ApplicationAuditService(rig.Context),
        Options.Create(new BatteryPassOptions { AppBaseUrl = DocumentTesting.BaseUrl }),
        rig.Clock,
        rig.Publication);

    /// <summary>The product data controller as a signed-in team member reaches it, with the given form posted.</summary>
    public static ProductDataController Controller(PublicationRig rig, IReadOnlyDictionary<string, string>? form = null, SoftwareVersionsSwitch? position = null)
    {
        var http = new DefaultHttpContext
        {
            User = TestAccounts.SignedIn(rig.Context, Who, AccessControlService.RoleAdmin),
        };
        http.Request.Form = new FormCollection((form ?? new Dictionary<string, string>()).ToDictionary(entry => entry.Key, entry => new StringValues(entry.Value)));
        return new ProductDataController(Pages(rig, position), Editor(rig, position), rig.Store, PageTesting.Documents(rig))
        {
            ControllerContext = new ControllerContext { HttpContext = http },
            TempData = new TempDataDictionary(http, new NoTempData()),
        };
    }

    public static PackCreationService Creation(PublicationRig rig, SoftwareVersionsSwitch? position = null) =>
        new(rig.Store, TestDemo.For(rig), rig.Pipeline, new TestIdentifierScheme(), DocumentTesting.Links, new ApplicationAuditService(rig.Context), rig.Clock, null, AttributeFormsTests.Forms, position ?? SoftwareVersionsSwitch.Off);

    public static BatteryPages Batteries(PublicationRig rig, SoftwareVersionsSwitch? position = null) => new(
        rig.Store,
        Editor(rig, position),
        Creation(rig, position),
        rig.Publication,
        new DocumentStore(rig.Context),
        DocumentTesting.Links,
        new ClusterRepository(rig.Context),
        new ApplicationAuditService(rig.Context),
        StatusChangeTests.Pages(rig),
        passports: SigningTesting.Passports(rig.Store),
        removal: PassportRemovalTests.Removal(rig));

    public static BatteryApi Api(PublicationRig rig, SoftwareVersionsSwitch? position = null) => new(
        rig.Store,
        rig.Pipeline,
        Creation(rig, position),
        rig.Publication,
        Batteries(rig, position),
        new ClusterRepository(rig.Context),
        new ApplicationAuditService(rig.Context),
        rig.Clock);

    public static UploadService Uploads(PublicationRig rig, SoftwareVersionsSwitch? position = null) =>
        new(rig.Store, rig.Pipeline, Api(rig, position), new ApplicationAuditService(rig.Context), rig.Clock, StatusChangeTests.Service(rig), [new NativeUploadFormat(), new BmsExportFormat()], rig.Publication);

    public static LoadRig Loader(PublicationRig rig, SoftwareVersionsSwitch? position = null) => new(rig, new BatteryPassWeb.Dpp.Loading.ProductDataLoader(
        rig.Store,
        Pages(rig, position),
        Editor(rig, position),
        rig.Pipeline,
        PageTesting.Documents(rig),
        new DocumentStore(rig.Context),
        DocumentTesting.Links,
        AttributeFormsTests.Forms,
        new ApplicationAuditService(rig.Context),
        new TestIdentifierScheme(),
        rig.Publication));

    public static AuditLines Audit(PublicationRig rig, SoftwareVersionsSwitch? position = null) =>
        new(rig.Store, new DocumentStore(rig.Context), AttributeFormsTests.Forms, rig.Context, position ?? SoftwareVersionsSwitch.Off);

    private sealed class NoTempData : ITempDataProvider
    {
        public IDictionary<string, object> LoadTempData(HttpContext context) => new Dictionary<string, object>();

        public void SaveTempData(HttpContext context, IDictionary<string, object> values)
        {
        }
    }
}
