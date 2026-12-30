using System.Globalization;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Patients;

/// <summary>
/// Fournit les RDV dont dépendent les dossiers patients :
/// <list type="bullet">
/// <item>le <b>périmètre d'un médecin</b> : les patients qui ont au moins un RDV avec lui, tous statuts, toutes dates
///   (regles-patients.md § 6) ;</item>
/// <item>les <b>repères</b> de la liste (dernier et prochain RDV, § 1) et l'<b>historique</b> d'un dossier (§ 7).</item>
/// </list>
/// <para>
/// Interface gardée depuis le lot 3 : <c>ServicePatients</c> ne dépend que d'elle. L'implémentation enregistrée est
/// <see cref="SourceRendezVousPatientEf"/> (lot Rendez-vous) ; les tests du lot 3 la remplacent encore par une source
/// en mémoire (<c>FabriquePatients</c>).
/// </para>
/// <para>
/// § 5 « recopie » : les RDV ne recopient pas l'identité du patient, ils la joignent. Une modification du dossier est donc
/// visible aussitôt dans ses RDV, sans écrire dans leurs lignes : leur version ne change pas.
/// </para>
/// </summary>
public interface ISourceRendezVousPatient
{
    /// <summary>Identifiants des patients qui ont au moins un RDV avec ce médecin (tous statuts, toutes dates).</summary>
    Task<IReadOnlyList<Guid>> PatientsDuMedecinAsync(Guid medecinId, CancellationToken ct);

    /// <summary>RDV de ces patients, tous statuts, passés et à venir ; seulement ceux du médecin s'il est donné.</summary>
    Task<IReadOnlyList<RdvDuPatient>> RendezVousDesPatientsAsync(IReadOnlyCollection<Guid> patientIds, Guid? medecinId, CancellationToken ct);
}

/// <summary>
/// RDV des patients lus dans la table des RDV, avec le résumé du médecin (jointure). Si les médecins avaient un jour
/// beaucoup de patients, <see cref="PatientsDuMedecinAsync"/> deviendrait une sous-requête <c>EXISTS</c> composée dans la
/// requête de la liste plutôt qu'une liste d'identifiants (index <c>(medecin_id, debut)</c> déjà en place).
/// </summary>
public sealed class SourceRendezVousPatientEf(CliniRdvDbContext db) : ISourceRendezVousPatient
{
    public async Task<IReadOnlyList<Guid>> PatientsDuMedecinAsync(Guid medecinId, CancellationToken ct) =>
        await db.RendezVous.AsNoTracking().Where(r => r.MedecinId == medecinId).Select(r => r.PatientId).Distinct().ToListAsync(ct);

    public async Task<IReadOnlyList<RdvDuPatient>> RendezVousDesPatientsAsync(IReadOnlyCollection<Guid> patientIds, Guid? medecinId,
        CancellationToken ct)
    {
        var rdvs = db.RendezVous.AsNoTracking().Where(r => patientIds.Contains(r.PatientId));
        if (medecinId is { } id) rdvs = rdvs.Where(r => r.MedecinId == id);
        var lignes = await (from r in rdvs
                            join m in db.Medecins on r.MedecinId equals m.Id
                            select new { Rdv = r, Medecin = new MedecinResume(m.Id, m.Nom, m.Prenoms, m.Specialite) })
            .ToListAsync(ct);
        return [.. lignes.Select(l => new RdvDuPatient(l.Rdv.Id, l.Rdv.PatientId, l.Medecin, l.Rdv.Debut, l.Rdv.Fin, l.Rdv.Motif,
            l.Rdv.Precisions, l.Rdv.Statut, l.Rdv.MotifAnnulation, l.Rdv.CommentaireAnnulation, l.Rdv.RappelSms, l.Rdv.CreePar,
            l.Rdv.CreeLe, l.Rdv.ArriveLe, l.Rdv.Version.ToString(CultureInfo.InvariantCulture)))];
    }
}
