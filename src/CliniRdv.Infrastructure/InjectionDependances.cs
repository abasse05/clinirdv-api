using System.ComponentModel.DataAnnotations;
using CliniRdv.Infrastructure.Auth;
using CliniRdv.Infrastructure.Comptes;
using CliniRdv.Infrastructure.Demo;
using CliniRdv.Infrastructure.Maintenance;
using CliniRdv.Infrastructure.Medecins;
using CliniRdv.Infrastructure.Patients;
using CliniRdv.Infrastructure.Persistance;
using CliniRdv.Infrastructure.Securite;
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
        services.AddScoped<SeedDemo>();
        // Point d'extension du lot Rendez-vous : à remplacer par une source qui lit la table des RDV
        // (voir ISourceRendezVousMedecin). TryAdd : un enregistrement fait avant celui-ci l'emporte.
        services.TryAddScoped<ISourceRendezVousMedecin, AucunRendezVous>();
        // Second point d'extension du lot Rendez-vous, côté patients (périmètre du médecin, repères, historique) :
        // voir ISourceRendezVousPatient.
        services.TryAddScoped<ISourceRendezVousPatient, AucunRendezVousPatient>();

        services.AddHostedService<NettoyageSessions>();

        return services;
    }

    /// <summary>Npgsql + noms en snake_case. Partagé par l'API et par la fabrique de l'outil dotnet-ef.</summary>
    public static void ConfigurerNpgsql(DbContextOptionsBuilder options, string chaineConnexion) =>
        options
            .UseNpgsql(chaineConnexion, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations"))
            .UseSnakeCaseNamingConvention();
}
