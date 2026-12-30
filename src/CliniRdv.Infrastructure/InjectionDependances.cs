using System.ComponentModel.DataAnnotations;
using CliniRdv.Infrastructure.Audit;
using CliniRdv.Infrastructure.Auth;
using CliniRdv.Infrastructure.Comptes;
using CliniRdv.Infrastructure.Demo;
using CliniRdv.Infrastructure.Maintenance;
using CliniRdv.Infrastructure.Medecins;
using CliniRdv.Infrastructure.Patients;
using CliniRdv.Infrastructure.Persistance;
using CliniRdv.Infrastructure.RendezVous;
using CliniRdv.Infrastructure.Securite;
using CliniRdv.Infrastructure.Statistiques;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CliniRdv.Infrastructure;

/// <summary>Chaîne de connexion (<c>ConnectionStrings:CliniRdv</c>, variable <c>ConnectionStrings__CliniRdv</c>).</summary>
public sealed class OptionsBaseDeDonnees
{
    public const string Section = "ConnectionStrings";

    [Required(ErrorMessage = "ConnectionStrings:CliniRdv manque (variable ConnectionStrings__CliniRdv, ou user-secrets en développement : scripts/postgres-local.sh).")]
    public string CliniRdv { get; set; } = "";
}

/// <summary>Enregistrement des services de l'Infrastructure dans le conteneur d'injection de dépendances.</summary>
public static class InjectionDependances
{
    public static IServiceCollection AjouterInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        // Options : liées à la configuration, validées au démarrage (l'API refuse de démarrer si un réglage manque).
        services.AddOptions<OptionsBaseDeDonnees>().Bind(configuration.GetSection(OptionsBaseDeDonnees.Section))
            .ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<OptionsJwt>().Bind(configuration.GetSection(OptionsJwt.Section)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<OptionsJwt>, ValidationOptionsJwt>();
        services.AddOptions<OptionsDemo>().Bind(configuration.GetSection(OptionsDemo.Section));
        services.AddOptions<OptionsMaintenance>().Bind(configuration.GetSection(OptionsMaintenance.Section));

        // DbContext : scoped (une instance par requête), configuré à la résolution depuis les options.
        services.AddDbContext<CliniRdvDbContext>((sp, options) =>
            ConfigurerNpgsql(options, sp.GetRequiredService<IOptions<OptionsBaseDeDonnees>>().Value.CliniRdv));

        // Horloge injectable : TimeProvider.System en production, FakeTimeProvider dans les tests.
        services.TryAddSingleton(TimeProvider.System);

        // Singletons : sans état propre à une requête, coûteux à construire (empreinte fantôme, clé de signature).
        services.AddSingleton<HacheurMotDePasse>();
        services.AddSingleton<EmetteurJetons>();
        // Scoped : dépendent du DbContext de la requête.
        services.AddScoped<ServiceAuthentification>();
        services.AddScoped<ServiceMedecins>();
        services.AddScoped<ServiceComptes>();
        services.AddScoped<ServicePatients>();
        services.AddScoped<ServiceRendezVous>();
        services.AddScoped<ServiceStatistiques>();
        services.AddScoped<ServiceAudit>();
        services.AddScoped<SeedDemo>();
        services.AddScoped<ReinitialisationDemo>();
        // Points d'extension des lots 2 et 3, branchés au lot Rendez-vous : les services des médecins et des patients
        // demandent une interface, et le conteneur leur donne désormais l'implémentation EF Core (au lieu des listes vides
        // d'avant). Les services eux-mêmes n'ont pas changé. Un test peut encore en substituer une autre (RemoveAll + Add).
        services.AddScoped<ISourceRendezVousMedecin, SourceRendezVousMedecinEf>();
        services.AddScoped<ISourceRendezVousPatient, SourceRendezVousPatientEf>();

        services.AddHostedService<NettoyageSessions>();

        return services;
    }

    /// <summary>Npgsql + noms en snake_case. Partagé par l'API et par la fabrique de l'outil dotnet-ef.</summary>
    public static void ConfigurerNpgsql(DbContextOptionsBuilder options, string chaineConnexion) =>
        options
            .UseNpgsql(chaineConnexion, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations"))
            .UseSnakeCaseNamingConvention();
}
