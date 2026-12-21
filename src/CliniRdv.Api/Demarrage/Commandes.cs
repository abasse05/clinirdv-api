using CliniRdv.Infrastructure.Demo;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CliniRdv.Api.Demarrage;

/// <summary>
/// Commandes de l'exécutable, en plus du service web :
/// <c>dotnet CliniRdv.Api.dll migrer</c> applique les migrations puis s'arrête (déploiement contrôlé) ;
/// <c>dotnet CliniRdv.Api.dll sante</c> interroge <c>/sante</c> en local (healthcheck Docker : l'image n'a ni shell ni curl).
/// </summary>
public static partial class Commandes
{
    /// <summary>Applique les migrations en attente. EF Core 9+ prend un verrou : deux instances ne migrent pas en même temps.</summary>
    public static async Task<int> MigrerAsync(WebApplication app)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CliniRdvDbContext>();
        var enAttente = (await db.Database.GetPendingMigrationsAsync()).ToList();
        // Sur une base neuve, EF Core journalise deux « fail » en lisant l'historique avant de le créer : bénin.
        await db.Database.MigrateAsync();
        var noms = string.Join(", ", enAttente);
        MigrationsAppliquees(app.Logger, enAttente.Count, noms);
        return 0;
    }

    /// <summary>Au démarrage du service : migrations si <c>Migrations__AuDemarrage=true</c>, puis seed si <c>Demo__Activer=true</c>.</summary>
    public static async Task PreparerAsync(WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("Migrations:AuDemarrage"))
            await MigrerAsync(app);

        if (!app.Services.GetRequiredService<IOptions<OptionsDemo>>().Value.Activer) return;
        if (app.Environment.IsProduction())
            throw new InvalidOperationException(
                "Demo__Activer=true est refusé en environnement Production : les mots de passe de démonstration sont publics. "
                + "Pour une démo hébergée, définir ASPNETCORE_ENVIRONMENT=Demo.");
        await using var scope = app.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<SeedDemo>().ExecuterAsync();
    }

    /// <summary>GET http://127.0.0.1:{port}/sante ; code de sortie 0 si 200, 1 sinon.</summary>
    public static async Task<int> VerifierSanteAsync()
    {
        var port = (Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS") ?? "8080").Split(';', ',')[0].Trim();
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
        try
        {
            using var reponse = await client.GetAsync(new Uri($"http://127.0.0.1:{port}/sante"));
            return reponse.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return 1;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrations appliquées : {Nombre} ({Noms}).")]
    private static partial void MigrationsAppliquees(ILogger journal, int nombre, string noms);
}
