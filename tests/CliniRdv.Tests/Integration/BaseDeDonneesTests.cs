using CliniRdv.Infrastructure;
using CliniRdv.Infrastructure.Persistance;
using CliniRdv.Tests.Integration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;

// Une seule base pour toute l'exécution des tests (fixture d'assembly xUnit v3), partagée par les classes de test.
// Chaque test crée ses propres comptes (e-mails uniques) et utilise sa propre adresse IP : ils restent indépendants.
[assembly: AssemblyFixture(typeof(BaseDeDonneesTests))]

namespace CliniRdv.Tests.Integration;

/// <summary>
/// Vrai PostgreSQL pour les tests d'intégration, migrations appliquées.
/// 1. Si <c>Tests:Postgres</c> (user-secrets du projet de tests, écrit par scripts/postgres-local.sh) ou la variable
///    <c>CLINIRDV_TESTS_PG</c> est définie : base jetable <c>clinirdv_tests_*</c> créée par ce rôle (devapi) sur le
///    serveur local, supprimée à la fin.
/// 2. Sinon : conteneur <c>postgres:16-alpine</c> (Testcontainers), si Docker est accessible.
/// 3. Ni l'un ni l'autre : échec explicite (jamais de test sauté en silence).
/// </summary>
public sealed class BaseDeDonneesTests : IAsyncLifetime
{
    private const string IdSecrets = "clinirdv-tests-9a3b7e51";

    private string? _chaineMaintenance;
    private string? _nomBase;
    private PostgreSqlContainer? _conteneur;

    public string ChaineConnexion { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        var configuration = new ConfigurationBuilder().AddUserSecrets(IdSecrets).Build();
        _chaineMaintenance = Environment.GetEnvironmentVariable("CLINIRDV_TESTS_PG") ?? configuration["Tests:Postgres"];

        if (!string.IsNullOrWhiteSpace(_chaineMaintenance))
        {
            _nomBase = $"clinirdv_tests_{Guid.NewGuid():N}"[..30];
            await using (var connexion = new NpgsqlConnection(_chaineMaintenance))
            {
                await connexion.OpenAsync();
                await using var commande = new NpgsqlCommand($"CREATE DATABASE \"{_nomBase}\"", connexion);
                await commande.ExecuteNonQueryAsync();
            }
            ChaineConnexion = new NpgsqlConnectionStringBuilder(_chaineMaintenance) { Database = _nomBase }.ConnectionString;
        }
        else
        {
            try
            {
                _conteneur = new PostgreSqlBuilder("postgres:16-alpine").Build();
                await _conteneur.StartAsync();
                ChaineConnexion = _conteneur.GetConnectionString();
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Aucune base de test : lancer scripts/postgres-local.sh (Tests:Postgres), définir CLINIRDV_TESTS_PG, "
                    + "ou rendre Docker accessible pour Testcontainers.", ex);
            }
        }

        var options = new DbContextOptionsBuilder<CliniRdvDbContext>();
        InjectionDependances.ConfigurerNpgsql(options, ChaineConnexion);
        await using var db = new CliniRdvDbContext(options.Options);
        await db.Database.MigrateAsync();
        // Numéros de dossier des tests à partir de P-100000 : les tests tournent en parallèle sur cette base, et le
        // seed de démonstration (SeedDemoTests) insère les numéros fixes du front (P-00087 à P-00712), qu'un dossier
        // de test ne doit jamais avoir pris avant lui.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE patients ALTER COLUMN numero RESTART WITH 100000");
    }

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        if (_nomBase is not null && _chaineMaintenance is not null)
        {
            await using var connexion = new NpgsqlConnection(_chaineMaintenance);
            await connexion.OpenAsync();
            await using var commande = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_nomBase}\" WITH (FORCE)", connexion);
            await commande.ExecuteNonQueryAsync();
        }
        if (_conteneur is not null) await _conteneur.DisposeAsync();
    }
}
