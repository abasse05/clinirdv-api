using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Patients;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// Source de RDV en mémoire, à la place de la vraie (<c>SourceRendezVousPatientEf</c>) : les tests des patients y déposent
/// des RDV pour vérifier le périmètre d'un médecin, les repères de la liste et l'historique sans passer par les règles de
/// prise. La vraie source est testée par <c>RendezVousTests</c>.
/// </summary>
public sealed class SourceRendezVousDeTest : ISourceRendezVousPatient
{
    private readonly ConcurrentBag<RdvDuPatient> _rdvs = [];

    public RdvDuPatient Ajouter(Guid patientId, Medecin medecin, DateTimeOffset debut, StatutRdv statut)
    {
        ArgumentNullException.ThrowIfNull(medecin);
        var rdv = new RdvDuPatient(Guid.CreateVersion7(), patientId, new MedecinResume(medecin.Id, medecin.Nom, medecin.Prenoms, medecin.Specialite),
            debut, debut.AddMinutes(30), "Consultation", null, statut, statut == StatutRdv.Annule ? MotifAnnulation.DemandePatient : null, null,
            true, "Yapi Adjoua", debut.AddDays(-7), null, "42");
        _rdvs.Add(rdv);
        return rdv;
    }

    public Task<IReadOnlyList<Guid>> PatientsDuMedecinAsync(Guid medecinId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<Guid>>([.. _rdvs.Where(r => r.Medecin.Id == medecinId).Select(r => r.PatientId).Distinct()]);

    public Task<IReadOnlyList<RdvDuPatient>> RendezVousDesPatientsAsync(IReadOnlyCollection<Guid> patientIds, Guid? medecinId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<RdvDuPatient>>([.. _rdvs.Where(r => patientIds.Contains(r.PatientId) && (medecinId is null || r.Medecin.Id == medecinId))]);
}

/// <summary>L'API avec la source de RDV en mémoire (une par classe de test).</summary>
public sealed class FabriquePatients(BaseDeDonneesTests bd) : FabriqueApi(bd)
{
    public SourceRendezVousDeTest RendezVous { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ISourceRendezVousPatient>();
            services.AddSingleton<ISourceRendezVousPatient>(RendezVous);
        });
    }
}

/// <summary>Dossiers propres à chaque test : un mot témoin aléatoire isole les recherches sur la base partagée.</summary>
public static class PatientsDeTest
{
    /// <summary>« qhzkwbmtrv » : 10 lettres aléatoires (les noms n'admettent pas de chiffres).</summary>
    public static string Temoin() => new([.. Enumerable.Range(0, 10).Select(_ => (char)('a' + RandomNumberGenerator.GetInt32(26)))]);

    /// <summary>Numéro mobile E.164 aléatoire : « +22507 » et 8 chiffres.</summary>
    public static string Telephone() =>
        "+22507" + RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", CultureInfo.InvariantCulture);

    /// <summary>Corps valide de création.</summary>
    public static Dictionary<string, object?> Corps(string nom, string prenoms, string? telephone = null, string date = "1990-06-12",
        string sexe = "Femme", string? adresse = null) => new()
    {
        ["nom"] = nom,
        ["prenoms"] = prenoms,
        ["sexe"] = sexe,
        ["dateNaissance"] = date,
        ["telephone"] = telephone ?? Telephone(),
        ["adresse"] = adresse,
    };

    /// <summary>Dossier écrit directement en base (sans contrôle de doublons), numéro tiré de la séquence.</summary>
    public static async Task<Patient> CreerAsync(FabriqueApi fabrique, string nom, string prenoms, string? telephone = null,
        string date = "1990-06-12", DateTimeOffset? creeLe = null)
    {
        var patient = Patient.Creer(
            new DonneesPatient(nom, prenoms, Sexe.Femme, DateOnly.Parse(date, CultureInfo.InvariantCulture), telephone ?? Telephone(), null),
            "Compte de test", creeLe ?? fabrique.Horloge.GetUtcNow());
        await fabrique.AvecBaseAsync(async db =>
        {
            db.Patients.Add(patient);
            await db.SaveChangesAsync();
        });
        return patient;
    }
}
