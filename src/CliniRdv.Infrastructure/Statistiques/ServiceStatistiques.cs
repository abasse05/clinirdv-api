using System.Data;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Statistiques;

/// <summary>
/// Indicateurs de la vue d'ensemble Admin (docs/api/regles-statistiques.md). Les comptages sont faits par PostgreSQL
/// (<c>GROUP BY</c>, <c>COUNT(*) FILTER</c>) : aucun RDV ni aucun patient n'est chargé. Restent en mémoire les jours et les
/// heures à zéro, qui n'existent pas en base, et le tri français des médecins. Le rôle est contrôlé avant, par la politique.
/// Durée de vie « scoped ».
/// </summary>
public sealed class ServiceStatistiques(CliniRdvDbContext db, TimeProvider horloge)
{
    public async Task<Activite> ActiviteAsync(PlageJours plage, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(plage);
        var maintenant = horloge.GetUtcNow();
        var precedente = ReglesStatistiques.Precedente(plage);

        // Repeatable Read : toutes les requêtes voient le même instantané. En Read Committed, un RDV pris entre deux
        // requêtes donnerait une somme par jour différente du total. Lecture seule : aucun conflit possible à la validation.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);

        var rdvs = RdvEntre(plage);
        var parStatut = await rdvs
            .GroupBy(r => r.Statut)
            .Select(g => new { Statut = g.Key, Total = g.Count(), Commences = g.Count(r => r.Debut < maintenant) })
            .ToListAsync(ct);
        // UtcDateTime : le jour et l'heure d'Abidjan sont ceux d'UTC (JourClinique), quel que soit le fuseau de la session SQL.
        var parJour = await rdvs
            .GroupBy(r => DateOnly.FromDateTime(r.Debut.UtcDateTime))
            .Select(g => new { Jour = g.Key, Total = g.Count() })
            .ToDictionaryAsync(g => g.Jour, g => g.Total, ct);
        var parHeure = plage.Jours > 1 ? null : await rdvs
            .GroupBy(r => r.Debut.UtcDateTime.Hour)
            .Select(g => new { Heure = g.Key, Total = g.Count() })
            .ToDictionaryAsync(g => g.Heure, g => g.Total, ct);
        var parMedecin = await rdvs
            .GroupBy(r => r.MedecinId)
            .Select(g => new { MedecinId = g.Key, Total = g.Count(), Annules = g.Count(r => r.Statut == StatutRdv.Annule) })
            .ToDictionaryAsync(g => g.MedecinId, ct);
        var totalPrecedent = await RdvEntre(precedente).CountAsync(ct);

        var debut = JourClinique.Minuit(plage.Du);
        var fin = JourClinique.Minuit(plage.Au.AddDays(1));
        var nouveauxPatients = await db.Patients.CountAsync(p => p.CreeLe >= debut && p.CreeLe < fin, ct);
        // Projection : seulement les colonnes utiles (ni les horaires en jsonb, ni la version).
        var medecins = await db.Medecins
            .Select(m => new { m.Id, m.Nom, m.Prenoms, m.Specialite, m.Actif, m.MotifInactivite, m.DateRetour })
            .ToListAsync(ct);
        await transaction.CommitAsync(ct);

        var fiches = medecins
            .OrderBy(m => m.Nom, Noms.Francais).ThenBy(m => m.Prenoms, Noms.Francais)
            .Select(m => new { Fiche = m, Resume = new MedecinResume(m.Id, m.Nom, m.Prenoms, m.Specialite), Rdv = parMedecin.GetValueOrDefault(m.Id) })
            .ToList();
        return new Activite(
            plage,
            parStatut.Sum(s => s.Total),
            Enum.GetValues<StatutRdv>().ToDictionary(s => s, s => parStatut.SingleOrDefault(x => x.Statut == s)?.Total ?? 0),
            parStatut.SingleOrDefault(s => s.Statut == StatutRdv.Planifie)?.Commences ?? 0,
            precedente,
            totalPrecedent,
            ReglesStatistiques.ParJour(plage, parJour),
            parHeure is null ? null : ReglesStatistiques.ParHeure(parHeure),
            // OrderByDescending est stable : à total égal, l'ordre par nom est gardé.
            [.. fiches.Where(f => f.Fiche.Actif || f.Rdv is not null)
                .Select(f => new ActiviteMedecin(f.Resume, f.Rdv?.Total ?? 0, f.Rdv?.Annules ?? 0))
                .OrderByDescending(a => a.Total)],
            medecins.Count(m => m.Actif),
            medecins.Count,
            [.. fiches.Where(f => !f.Fiche.Actif)
                .Select(f => new MedecinInactif(f.Resume, FormatMedecin.LibelleInactivite(f.Fiche.MotifInactivite, f.Fiche.DateRetour)))],
            nouveauxPatients);
    }

    /// <summary>
    /// RDV dont le début tombe dans la plage. Bornes <c>[du 00h00, lendemain de au 00h00[</c> sur la colonne brute : l'index
    /// sur <c>debut</c> sert, ce qu'une fonction appliquée à la colonne empêcherait.
    /// </summary>
    private IQueryable<Rdv> RdvEntre(PlageJours plage)
    {
        var debut = JourClinique.Minuit(plage.Du);
        var fin = JourClinique.Minuit(plage.Au.AddDays(1));
        return db.RendezVous.Where(r => r.Debut >= debut && r.Debut < fin);
    }
}
