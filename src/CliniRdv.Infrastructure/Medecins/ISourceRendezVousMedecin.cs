using CliniRdv.Domaine.Medecins;

namespace CliniRdv.Infrastructure.Medecins;

/// <summary>
/// <b>Point d'extension du lot Rendez-vous.</b> Fournit aux règles de reprogrammation (<c>ReglesReprogrammation</c>,
/// Domaine) les RDV d'un médecin qui peuvent devenir « à reprogrammer » : <c>Planifie</c> et pas encore commencés.
/// <para>
/// Les RDV n'existent pas encore : l'implémentation enregistrée est <see cref="AucunRendezVous"/> (liste vide). La
/// route <c>GET /medecins/{id}/a-reprogrammer</c> renvoie donc <c>[]</c> et une modification de fiche ne répond jamais
/// 409 <c>rdv-a-reprogrammer</c>. Tout le reste est déjà câblé et testé (règles, 409 avec l'extension
/// <c>rendezVous</c>, confirmation par <c>rdvConfirmes</c>, journal « · N RDV à reprogrammer (confirmé) »).
/// </para>
/// <para>
/// Au lot Rendez-vous : écrire une implémentation EF Core (requête sur la table des RDV, filtrée par médecin, statut
/// <c>Planifie</c> et début &gt; <paramref name="maintenant"/>, avec le patient) et remplacer l'enregistrement dans
/// <c>InjectionDependances</c>. La modification de fiche devra alors relire les RDV dans la même transaction que
/// l'écriture (verrou sur les RDV du médecin) pour qu'un RDV pris entre-temps ne passe pas inaperçu.
/// </para>
/// </summary>
public interface ISourceRendezVousMedecin
{
    Task<IReadOnlyList<RdvPlanifie>> PlanifiesAVenirAsync(Guid medecinId, DateTimeOffset maintenant, CancellationToken ct);
}

/// <summary>Implémentation provisoire, en attendant le lot Rendez-vous : aucun RDV.</summary>
public sealed class AucunRendezVous : ISourceRendezVousMedecin
{
    public Task<IReadOnlyList<RdvPlanifie>> PlanifiesAVenirAsync(Guid medecinId, DateTimeOffset maintenant, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RdvPlanifie>>([]);
}
