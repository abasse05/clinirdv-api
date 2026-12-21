using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CliniRdv.Infrastructure.Maintenance;

/// <summary>Réglage <c>Maintenance:Activer</c> (vrai par défaut ; coupé dans les tests d'intégration).</summary>
public sealed class OptionsMaintenance
{
    public const string Section = "Maintenance";
    public bool Activer { get; set; } = true;
}

/// <summary>
/// Service d'arrière-plan (hosted service) : toutes les heures, supprime les compteurs d'échecs périmés et les
/// sessions expirées depuis plus de 7 jours (leurs jetons partent en cascade). Le journal d'audit n'est jamais touché.
/// </summary>
public sealed partial class NettoyageSessions(
    IServiceScopeFactory scopes, TimeProvider horloge, IOptions<OptionsMaintenance> options, ILogger<NettoyageSessions> journal) : BackgroundService
{
    private static readonly TimeSpan Periode = TimeSpan.FromHours(1);
    private static readonly TimeSpan ConservationSessions = TimeSpan.FromDays(7);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Activer) return;
        using var minuterie = new PeriodicTimer(Periode, horloge);
        do
        {
            try
            {
                await NettoyerAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                NettoyageImpossible(journal, ex);
            }
        }
        while (await minuterie.WaitForNextTickAsync(stoppingToken));
    }

    private async Task NettoyerAsync(CancellationToken ct)
    {
        // Un hosted service est un singleton : il ouvre son propre scope pour obtenir un DbContext (scoped).
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CliniRdvDbContext>();
        var maintenant = horloge.GetUtcNow();
        var debutFenetre = maintenant - ReglesBlocage.Fenetre;
        var limiteSessions = maintenant - ConservationSessions;

        var tentatives = await db.TentativesConnexion
            .Where(t => (t.BloqueJusqua == null || t.BloqueJusqua <= maintenant)
                && (t.PremierEchec == null || t.PremierEchec <= debutFenetre))
            .ExecuteDeleteAsync(ct);
        var sessions = await db.Sessions.Where(s => s.ExpireLe < limiteSessions).ExecuteDeleteAsync(ct);
        if (tentatives + sessions > 0) NettoyageFait(journal, tentatives, sessions);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Nettoyage des sessions impossible.")]
    private static partial void NettoyageImpossible(ILogger journal, Exception ex);

    [LoggerMessage(Level = LogLevel.Information, Message = "Nettoyage : {Tentatives} compteur(s) d'échecs et {Sessions} session(s) supprimés.")]
    private static partial void NettoyageFait(ILogger journal, int tentatives, int sessions);
}
