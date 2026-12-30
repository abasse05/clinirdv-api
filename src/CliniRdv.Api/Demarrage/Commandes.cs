using CliniRdv.Infrastructure.Demo;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CliniRdv.Api.Demarrage;

/// <summary>
/// Commandes de l'exécutable, en plus du service web :
/// <c>dotnet CliniRdv.Api.dll migrer</c> applique les migrations puis s'arrête (déploiement contrôlé) ;
/// <c>dotnet CliniRdv.Api.dll reinitialiser-demo [--forcer]</c> recale les RDV de démonstration sur la semaine courante ;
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

    /// <summary>
    /// Au démarrage du service : migrations si <c>Migrations__AuDemarrage=true</c>, puis, si <c>Demo__Activer=true</c>,
    /// seed de démonstration et recalage des RDV de démo s'ils ne sont pas sur la semaine courante. Le recalage ne fait
    /// jamais échouer le démarrage : une erreur est journalisée.
    /// </summary>
    public static async Task PreparerAsync(WebApplication app)
    {
        if (app.Configuration.GetValue<bool>("Migrations:AuDemarrage"))
            await MigrerAsync(app);

        if (!app.Services.GetRequiredService<IOptions<OptionsDemo>>().Value.Activer) return;
        if (app.Environment.IsProduction())
            throw new InvalidOperationException(
                "Demo__Activer=true est refusé en environnement Production : les mots de passe de démonstration sont publics. "
                + "Pour une démo hébergée, définir ASPNETCORE_ENVIRONMENT=Demo.");
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<SeedDemo>().ExecuterAsync();

        try
        {
            await using var scope = app.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ReinitialisationDemo>().ExecuterAsync(forcer: false);
        }
        catch (Exception ex) when (ex is DbUpdateException or NpgsqlException or InvalidOperationException)
        {
            RecalageDemoEchoue(app.Logger, ex);
        }
    }

    /// <summary>
    /// <c>reinitialiser-demo [--forcer]</c> : recale les RDV de démonstration sur la semaine courante, s'ils n'y sont pas
    /// déjà (ou toujours, avec <c>--forcer</c>). Critère unique : <c>Demo__Activer=true</c>, quel que soit l'environnement ;
    /// refus clair et code 1 sinon. Ne crée ni compte ni fiche : l'API doit avoir démarré une fois avec la démo activée.
    /// </summary>
    public static async Task<int> ReinitialiserDemoAsync(WebApplication app, bool forcer)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var resultat = await scope.ServiceProvider.GetRequiredService<ReinitialisationDemo>().ExecuterAsync(forcer);
        var (code, message) = CompteRendu(resultat);
        if (code == 0) ReinitialisationFaite(app.Logger, message);
        else ReinitialisationRefusee(app.Logger, message);
        return code;
    }

    /// <summary>Code de sortie et phrase de la commande <c>reinitialiser-demo</c>.</summary>
    public static (int Code, string Message) CompteRendu(ResultatReinitialisationDemo resultat) => resultat switch
    {
        ResultatReinitialisationDemo.DemoInactive =>
            (1, "Réinitialisation refusée : Demo__Activer n'est pas activé (Demo__Activer=true pour une démo)."),
        ResultatReinitialisationDemo.DonneesAbsentes =>
            (1, "Réinitialisation refusée : médecins ou patients de démonstration absents. Démarrer l'API une fois avec Demo__Activer=true."),
        ResultatReinitialisationDemo.DejaCalee d =>
            (0, $"RDV de démo déjà calés sur la semaine courante ({d.Presents}) : rien à faire (--forcer pour les recréer)."),
        ResultatReinitialisationDemo.Reinitialisee r =>
            (0, $"RDV de démo recréés : {r.Crees}, semaine du {r.Lundi:yyyy-MM-dd} ; sautés (créneau d'un utilisateur) : {r.Sautes}."),
        _ => throw new ArgumentOutOfRangeException(nameof(resultat)),
    };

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

    [LoggerMessage(Level = LogLevel.Error, Message = "Recalage des RDV de démo impossible : le service démarre sans lui.")]
    private static partial void RecalageDemoEchoue(ILogger journal, Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Message}")]
    private static partial void ReinitialisationFaite(ILogger journal, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Message}")]
    private static partial void ReinitialisationRefusee(ILogger journal, string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "Migrations appliquées : {Nombre} ({Noms}).")]
    private static partial void MigrationsAppliquees(ILogger journal, int nombre, string noms);
}
