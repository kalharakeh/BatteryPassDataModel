// Battery Pass - (c) 2026 Kassem Al-Harakeh <kassem.elharakeh@gmail.com>. Proprietary - all rights reserved.
// Unauthorised copying, modification, reverse engineering or redistribution is prohibited. See LICENSE.
using BatteryPassWeb.Dpp.Access;
using BatteryPassWeb.Dpp.Api;
using BatteryPassWeb.Dpp.Audit;
using BatteryPassWeb.Dpp.Documents;
using BatteryPassWeb.Dpp.Editing;
using BatteryPassWeb.Dpp.Forms;
using BatteryPassWeb.Dpp.Identifiers;
using BatteryPassWeb.Dpp.Pages;
using BatteryPassWeb.Dpp.Publication;
using BatteryPassWeb.Dpp.Schemas;
using BatteryPassWeb.Dpp.Signing;
using BatteryPassWeb.Dpp.Store;
using BatteryPassWeb.Dpp.Uploads;
using BatteryPassWeb.Dpp.Values;
using Microsoft.Extensions.DependencyInjection.Extensions;

[assembly: System.Reflection.AssemblyMetadata("DppPipeline", "chain-7/kah-0415")]

namespace BatteryPassWeb.Dpp;

public static class DppServiceCollectionExtensions
{
    // Battery Pass · Kassem Al-Harakeh
    /// <summary>
    /// Registers the V3 passport services (design section 3). They need MongoContext, ApplicationAuditService,
    /// DemoSigningKeyService, ClusterRepository and the BatteryPassOptions (APP_BASE_URL for document links).
    /// </summary>
    public static IServiceCollection AddDpp(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.TryAddSingleton(TimeProvider.System);
        // Decision 127: the app (which always has its configuration) shows the software versions only when DPP_SOFTWARE_VERSIONS
        // is on; services built without any configuration (some tests) keep SV1 as it is.
        services.TryAddSingleton(provider => provider.GetService<IConfiguration>() is { } configuration ? SoftwareVersionsSwitch.From(configuration) : SoftwareVersionsSwitch.On);
        services.AddSingleton(_ => OfficialSchemas.Load());
        services.AddSingleton<AttributeValueValidator>();
        services.AddSingleton<AttributeValueNormalizer>();
        services.AddSingleton<DppStore>();
        services.AddSingleton<IIdentifierScheme>(provider =>
        {
            var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<BatteryPassWeb.Configuration.BatteryPassOptions>>();
            return IdentifierForms.IsConfigured(options.Value)
                ? new DunsIdentifierScheme(options, provider.GetRequiredService<DppStore>())
                : new TestIdentifierScheme();
        });
        services.AddSingleton<SavePipeline>();
        services.AddSingleton<BatteryIdPool>();
        services.AddSingleton<PackCreationService>();
        services.AddSingleton<StatusChangeService>();
        services.AddSingleton<SoftwareVersionService>();
        services.AddSingleton<SuccessionService>();
        services.AddSingleton<PassportMarks>();
        services.AddSingleton<PassportRemoval>(); // a passport removed after recycling or export (finding R08)
        services.AddSingleton<HandOverService>();
        services.AddTransient<HandOverMailer>(); // finding U19; transient, as the e-mail sender is
        services.AddSingleton<PassportSigner>();
        services.AddSingleton<PublicationChecks>();
        services.AddSingleton<PublicationService>();
        services.AddSingleton<IPackChangeListener>(provider => provider.GetRequiredService<PublicationService>());
        services.AddHostedService<PassportCheckService>(); // decision 65: the hourly check of all published passports
        services.AddSingleton<PassportReader>();
        services.AddSingleton<DppLinks>();
        services.AddSingleton<DocumentStore>();
        services.AddSingleton<DocumentService>();
        services.AddSingleton<AttributeForms>();
        services.AddSingleton<RecordEditor>();
        services.AddSingleton<ProductDataPages>();
        services.AddSingleton<Loading.ProductDataLoader>(); // product data from the owner's Excel workbook (decision 83)
        services.AddSingleton<StatusPages>();
        services.AddSingleton<LiveTrends>();
        services.AddSingleton<BatteryPages>();
        services.AddSingleton<ClusterBatteryPages>();
        _ = GuestAccess.Zone; // review N5: a server without Stockholm's zone fails here, at start, not on a guest's first read
        services.AddSingleton<GuestGrants>(); // guest access to named batteries until an end date (R13)
        services.AddSingleton<GuestPages>();
        services.AddSingleton<DppReaders>();
        services.AddSingleton<DemoBoundary>(); // what is inside the demo (finding R03)
        services.AddSingleton<ReaderPages>();
        services.AddSingleton<PassportApi>();
        services.AddSingleton<BatteryApi>();
        services.AddSingleton<IUploadAdapter, NativeUploadFormat>();
        services.AddSingleton<IUploadAdapter, BmsExportFormat>();
        services.AddSingleton<UploadService>();
        services.AddSingleton<UploadPages>();
        services.AddSingleton<PassportPages>();
        services.AddSingleton<AuditLines>();
        services.AddSingleton<ClusterHistory>();
        services.AddSingleton<RestrictedReads>(); // the use notice and the log for restricted data (finding R11)
        return services;
    }
}
