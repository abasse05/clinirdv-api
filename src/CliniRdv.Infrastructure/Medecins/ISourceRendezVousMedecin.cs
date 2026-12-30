using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Medecins;

/// <summary>
/// Fournit aux règles de reprogrammation (<c>ReglesReprogrammation</c>, Domaine) les RDV d'un médecin qui peuvent devenir
/// « à reprogrammer » : <c>Planifie</c> et pas encore commencés (regles-medecins.md § 6 et 7).
/// <para>
/// Interface gardée depuis le lot 2 : <c>ServiceMedecins</c> ne dépend que d'elle. Au lot 2, l'implémentation enregistrée
/// était une liste vide (<c>AucunRendezVous</c>) ; depuis le lot Rendez-vous, c'est <see cref="SourceRendezVousMedecinEf"/>,
/// enregistrée dans <c>InjectionDependances</c>. Rien d'autre n'a changé dans le service.
/// </para>
/// </summary>
public interface ISourceRendezVousMedecin
{
    Task<IReadOnlyList<RdvPlanifie>> PlanifiesAVenirAsync(Guid medecinId, DateTimeOffset maintenant, CancellationToken ct);
}

/// <summary>
/// RDV planifiés à venir d'un médecin, lus dans la table des RDV avec le contact du patient (pour le rappeler). Appelée
/// par <c>ServiceMedecins.ModifierAsync</c> après le verrou <c>FOR UPDATE</c> de la fiche : aucune prise ne peut se
/// glisser entre cette lecture et l'écriture de la fiche.
/// </summary>
public sealed class SourceRendezVousMedecinEf(CliniRdvDbContext db) : ISourceRendezVousMedecin
{
    public async Task<IReadOnlyList<RdvPlanifie>> PlanifiesAVenirAsync(Guid medecinId, DateTimeOffset maintenant, CancellationToken ct) =>
        await (from r in db.RendezVous.AsNoTracking()
               join p in db.Patients on r.PatientId equals p.Id
               where r.MedecinId == medecinId && r.Statut == StatutRdv.Planifie && r.Debut > maintenant
               orderby r.Debut
               select new RdvPlanifie(r.Id, r.MedecinId, r.Debut, r.Fin, r.Motif, r.Statut, new PatientContact(p.Id, p.Nom, p.Prenoms, p.Telephone)))
            .ToListAsync(ct);
}
