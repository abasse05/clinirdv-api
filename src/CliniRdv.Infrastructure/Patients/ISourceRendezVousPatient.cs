using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Infrastructure.Patients;

/// <summary>
/// <b>Point d'extension du lot Rendez-vous, côté patients.</b> Fournit les RDV dont dépendent les dossiers patients :
/// <list type="bullet">
/// <item>le <b>périmètre d'un médecin</b> : les patients qui ont au moins un RDV avec lui, tous statuts, toutes dates
///   (regles-patients.md § 6) ;</item>
/// <item>les <b>repères</b> de la liste (dernier et prochain RDV, § 1) et l'<b>historique</b> d'un dossier (§ 7).</item>
/// </list>
/// <para>
/// Les RDV n'existent pas encore : l'implémentation enregistrée est <see cref="AucunRendezVousPatient"/> (listes vides).
/// Conséquences, voulues et documentées dans docs/branchement-front.md :
/// <list type="bullet">
/// <item>un Médecin ne voit aucun patient (liste vide, 403 sur toute fiche) ;</item>
/// <item><c>dernierRdv</c> et <c>prochainRdv</c> valent <c>null</c>, l'historique est vide, <c>derniereVisite</c> vaut <c>null</c>.</item>
/// </list>
/// Les règles (repères, tri, dernière visite) sont dans <c>ReglesPatients</c> (Domaine) et déjà testées, y compris de
/// bout en bout avec une source de test en mémoire.
/// </para>
/// <para>
/// Au lot Rendez-vous :
/// <list type="number">
/// <item>écrire une implémentation EF Core (table des RDV filtrée par patients, et par médecin s'il est donné, avec la
///   fiche médecin pour <see cref="MedecinResume"/>) et remplacer l'enregistrement dans <c>InjectionDependances</c> ;</item>
/// <item>si les médecins ont beaucoup de patients, remplacer <see cref="PatientsDuMedecinAsync"/> par une sous-requête
///   (<c>EXISTS</c> sur les RDV) composée dans la requête de la liste, plutôt qu'une liste d'identifiants ;</item>
/// <item>§ 5 « recopie » : si les RDV recopient le nom, les prénoms, le téléphone, le sexe et la date de naissance du
///   patient, la modification d'un dossier (<c>ServicePatients.ModifierAsync</c>) devra les mettre à jour dans la même
///   transaction, sans changer la version des RDV. Une clé étrangère vers <c>patients</c> lue par jointure évite cette
///   recopie.</item>
/// </list>
/// </para>
/// </summary>
public interface ISourceRendezVousPatient
{
    /// <summary>Identifiants des patients qui ont au moins un RDV avec ce médecin (tous statuts, toutes dates).</summary>
    Task<IReadOnlyList<Guid>> PatientsDuMedecinAsync(Guid medecinId, CancellationToken ct);

    /// <summary>RDV de ces patients, tous statuts, passés et à venir ; seulement ceux du médecin s'il est donné.</summary>
    Task<IReadOnlyList<RdvDuPatient>> RendezVousDesPatientsAsync(IReadOnlyCollection<Guid> patientIds, Guid? medecinId, CancellationToken ct);
}

/// <summary>Implémentation provisoire, en attendant le lot Rendez-vous : aucun RDV.</summary>
public sealed class AucunRendezVousPatient : ISourceRendezVousPatient
{
    public Task<IReadOnlyList<Guid>> PatientsDuMedecinAsync(Guid medecinId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Guid>>([]);

    public Task<IReadOnlyList<RdvDuPatient>> RendezVousDesPatientsAsync(IReadOnlyCollection<Guid> patientIds, Guid? medecinId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RdvDuPatient>>([]);
}
