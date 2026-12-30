using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Audit;

/// <summary>Page du journal ; <paramref name="Total"/> compte les entrées qui passent les filtres.</summary>
public sealed record PageAudit(IReadOnlyList<EntreeAudit> Entrees, int Total, int Page, int Taille);

/// <summary>
/// Lecture du journal d'audit (docs/api/regles-audit.md), réservée à l'Admin par la politique de la route. Le journal est en
/// ajout seul : ce service ne sait que lire, et les entrées sont inscrites par les services qui font les actions.
/// Les lectures ne sont pas journalisées. Durée de vie « scoped ».
/// </summary>
public sealed class ServiceAudit(CliniRdvDbContext db)
{
    /// <summary>
    /// GET /audit : du plus récent au plus ancien. À date égale, le numéro (croissant, unique) départage : l'ordre est
    /// total, donc aucune entrée n'apparaît sur deux pages. Une page au-delà de la dernière est vide, avec le total exact.
    /// </summary>
    public async Task<PageAudit> ListerAsync(FiltreAudit filtre, int page, int taille, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filtre);
        var entrees = db.JournalAudit.AsNoTracking();
        if (filtre.UtilisateurId is { } utilisateur) entrees = entrees.Where(e => e.UtilisateurId == utilisateur);
        if (filtre.Type is { } type) entrees = entrees.Where(e => e.Type == type);
        if (filtre.Plage is { } plage)
        {
            var debut = JourClinique.Minuit(plage.Du);
            var fin = JourClinique.Minuit(plage.Au.AddDays(1));
            entrees = entrees.Where(e => e.Date >= debut && e.Date < fin);
        }
        var total = await entrees.CountAsync(ct);
        var items = await entrees
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.Numero)
            .Skip((page - 1) * taille).Take(taille)
            .ToListAsync(ct);
        return new PageAudit(items, total, page, taille);
    }

    /// <summary>GET /audit/{id} : l'entrée complète, ou <c>null</c>.</summary>
    public Task<EntreeAudit?> LireAsync(Guid id, CancellationToken ct) =>
        db.JournalAudit.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct);
}
