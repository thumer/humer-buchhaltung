using Azure.Core;
using Azure.Identity;
using HumerBuchhaltung.Application.Anlagen;
using HumerBuchhaltung.Application.Audit;
using HumerBuchhaltung.Application.Auswertung;
using HumerBuchhaltung.Application.Backup;
using HumerBuchhaltung.Application.Belege;
using HumerBuchhaltung.Application.Buchhaltung;
using HumerBuchhaltung.Application.Diagnostics;
using HumerBuchhaltung.Application.Eigenverbrauch;
using HumerBuchhaltung.Application.Email;
using HumerBuchhaltung.Application.Export;
using HumerBuchhaltung.Application.Fahrten;
using HumerBuchhaltung.Application.Mandanten;
using HumerBuchhaltung.Application.Rechnungen;
using HumerBuchhaltung.Application.Stammdaten;
using HumerBuchhaltung.Application.Start;
using HumerBuchhaltung.Application.Uebernahmen;
using HumerBuchhaltung.Application.Uva;
using HumerBuchhaltung.Application.Vermittlung;
using HumerBuchhaltung.Application.Vorlagen;
using HumerBuchhaltung.Infrastructure.Anlagen;
using HumerBuchhaltung.Infrastructure.Audit;
using HumerBuchhaltung.Infrastructure.Auswertung;
using HumerBuchhaltung.Infrastructure.Backup;
using HumerBuchhaltung.Infrastructure.Belege;
using HumerBuchhaltung.Infrastructure.Belege.Erkennung;
using HumerBuchhaltung.Infrastructure.Buchhaltung;
using HumerBuchhaltung.Infrastructure.Eigenverbrauch;
using HumerBuchhaltung.Infrastructure.Email;
using HumerBuchhaltung.Infrastructure.Export;
using HumerBuchhaltung.Infrastructure.Fahrten;
using HumerBuchhaltung.Infrastructure.Identity;
using HumerBuchhaltung.Infrastructure.Mandanten;
using HumerBuchhaltung.Infrastructure.Persistence;
using HumerBuchhaltung.Infrastructure.Rechnungen;
using HumerBuchhaltung.Infrastructure.Stammdaten;
using HumerBuchhaltung.Infrastructure.Start;
using HumerBuchhaltung.Infrastructure.Uebernahmen;
using HumerBuchhaltung.Infrastructure.Uva;
using HumerBuchhaltung.Infrastructure.Vermittlung;
using HumerBuchhaltung.Infrastructure.Vorlagen;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace HumerBuchhaltung.Infrastructure;

public static class DependencyInjection
{
    /// <summary>
    /// Registers everything that talks to the outside world. Returns whether a database is
    /// configured; sign-in needs one, the demo mode can run without.
    /// </summary>
    public static bool AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        bool requireSecureCookies)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IDatabaseStatus, DatabaseStatus>();
        var emailSection = configuration.GetSection(EmailOptions.SectionName);
        services.Configure<EmailOptions>(emailSection);
        if (emailSection.Get<EmailOptions>() is { IsConfigured: true })
        {
            services.AddSingleton<IEmailSender, AcsEmailSender>();
        }
        else
        {
            services.AddSingleton<IEmailSender, LoggingEmailSender>();
        }

        // Belegerkennung only when set up; otherwise it is off and the Belegprüfung says so.
        var erkennungSection = configuration.GetSection(BelegerkennungOptions.SectionName);
        services.Configure<BelegerkennungOptions>(erkennungSection);
        if (erkennungSection.Get<BelegerkennungOptions>() is { IsConfigured: true })
        {
            services.TryAddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
            // No redirects: the token goes to the configured endpoint only, never to an address an answer names.
            services.AddHttpClient<IBelegErkennung, ContentUnderstandingBelegErkennung>()
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
            services.AddHostedService<BelegerkennungVorbereitung>();
        }
        else
        {
            services.AddSingleton<IBelegErkennung, NichtEingerichteteBelegErkennung>();
        }

        var connectionString = configuration.GetConnectionString(AppDbContext.ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        // Each request gets its own scope with no Mandant open; the access check opens one.
        services.AddScoped<MandantScope>();
        services.TryAddScoped<IActorProvider, SystemActorProvider>();
        services.AddScoped<AuditInterceptor>();
        services.AddDbContext<AppDbContext>((provider, options) => options
            .UseAppSqlServer(connectionString)
            .AddInterceptors(provider.GetRequiredService<AuditInterceptor>()));
        services.AddScoped<IMandantAccessService, MandantAccessService>();
        services.AddScoped<IMandantAdministrationService, MandantAdministrationService>();
        services.AddScoped<IAuditLogService, AuditLogService>();
        services.AddScoped<IStammdatenService, StammdatenService>();
        services.AddScoped<IStammdatenImportService, StammdatenImportService>();
        services.AddScoped<IBelegService, BelegService>();
        services.AddScoped<IBelegerkennungService, BelegerkennungService>();
        services.AddSingleton<BelegerkennungSperre>();
        services.AddScoped<IAnlagenverzeichnisService, AnlagenverzeichnisService>();
        services.AddScoped<IVorlagenService, VorlagenService>();
        // The invoices reach the Buchungen they own through the concrete service (payment and Storno of their Buchung).
        services.AddScoped<BuchungService>();
        services.AddScoped<IBuchungService>(provider => provider.GetRequiredService<BuchungService>());
        services.AddScoped<IVorschlagService, VorschlagService>();

        // Merging two Buchungen changes the payment of the staying one through the concrete service, by its checks.
        services.AddScoped<IDoppelteService, DoppelteService>();
        services.AddScoped<IEinnahmenAusgabenService, EinnahmenAusgabenService>();
        services.AddScoped<IUvaService, UvaService>();
        services.AddScoped<IFahrtenService, FahrtenService>();
        services.AddScoped<IEigenverbrauchService, EigenverbrauchService>();
        services.AddScoped<IUebernahmeService, UebernahmeService>();
        services.AddScoped<IOffenePunkteService, OffenePunkteService>();
        services.AddScoped<IRechnungService, RechnungService>();
        services.AddScoped<Application.Sozialversicherung.IGsvgAusnahmeService, Sozialversicherung.GsvgAusnahmeService>();
        services.AddScoped<IVermittlungsfallService, VermittlungsfallService>();
        services.AddScoped<Application.Jahresabschluss.IJahresabschlussService, Jahresabschluss.JahresabschlussService>();

        // The Arbeitnehmerveranlagung: the Lohnzettel of the paying offices, and the Ausfüllhilfe calculated from them.
        services.AddScoped<Application.Veranlagung.ILohnzettelService, Veranlagung.LohnzettelService>();
        services.AddScoped<Application.Veranlagung.IVeranlagungService, Veranlagung.VeranlagungService>();

        Assistent.AssistentSetup.AddAssistent(services, configuration);
        Postfach.PostfachSetup.AddPostfach(services, configuration);

        // Bank statements; the fixed rules are the one proposer for now, an assistant may join as a further IBankVorschlaggeber.
        services.AddScoped<Application.Bank.IBankService, Bank.BankService>();
        services.AddScoped<Application.Bank.IBankVorschlaggeber, Bank.RegelVorschlaggeber>();
        services.AddScoped<JahresdatenLeser>();
        services.AddScoped<IExportService, ExportService>();
        services.AddScoped<IJahresmappeService, JahresmappeService>();
        services.AddSingleton<JahresmappeSperre>();
        services.TryAddSingleton(JahresmappeGrenzen.Standard);

        // The Prüflauf: the fixed rules over what the loader prepares; further sources of hints register an IPruefhinweisgeber.
        services.AddScoped<Pruefung.PruefGrundlagenLader>();
        services.AddScoped<Application.Pruefung.IPruefungService, Pruefung.PruefungService>();

        // The review by the language model, only on request; its stored conjectures join every run as a further source.
        services.AddScoped<Application.Pruefung.IPruefDurchsichtService, Pruefung.PruefDurchsichtService>();
        services.AddScoped<Application.Pruefung.IPruefhinweisgeber, Pruefung.DurchsichtHinweisgeber>();
        services.AddSingleton<Pruefung.PruefDurchsichtSperre>();
        services.AddOptions<Pruefung.PruefDurchsichtOptions>()
            .Bind(configuration.GetSection(Pruefung.PruefDurchsichtOptions.SectionName))
            .Validate(eingestellt => eingestellt.Fehler().Count == 0, "The settings of section PruefDurchsicht are invalid; see PruefDurchsichtOptions.Fehler.")
            .ValidateOnStart();

        // Files live in the storage account when one is configured (Azure), otherwise in a folder.
        var storageSection = configuration.GetSection(StorageOptions.SectionName);
        services.Configure<StorageOptions>(storageSection);
        if (string.IsNullOrWhiteSpace(storageSection.Get<StorageOptions>()?.BlobEndpoint))
        {
            services.AddSingleton<IDocumentStore, FileSystemDocumentStore>();
        }
        else
        {
            services.AddSingleton<IDocumentStore, BlobDocumentStore>();
        }

        services.AddSingleton(new DatabaseConnectionString(LocalDbConnection.Resolve(connectionString)));
        services.AddScoped<IBackupService, BackupService>();
        services.AddScoped<IBackupAdministrationService, BackupAdministrationService>();
        services.AddAppIdentity(requireSecureCookies);
        services.AddHostedService<InitialAdminSeeder>();
        return true;
    }

    /// <summary>
    /// The one place that configures SQL Server access, shared by the application,
    /// the migrator and the design-time tools.
    /// </summary>
    public static DbContextOptionsBuilder UseAppSqlServer(this DbContextOptionsBuilder options, string connectionString) =>
        options.UseSqlServer(
            LocalDbConnection.Resolve(connectionString),
            sql => sql.EnableRetryOnFailure());
}
