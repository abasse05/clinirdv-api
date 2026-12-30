using System.Globalization;
using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// Rendez-vous (regles-rendez-vous.md) : prise, créneaux, liste, fiche, reprogrammation, arrivée, statut, annulation,
/// restauration, périmètre du Médecin, journal, et l'anti double réservation garantie par la base. Chaque test crée son
/// médecin et ses patients : aucun créneau partagé entre tests sur la base commune.
/// </summary>
public sealed class RendezVousTests(FabriqueRdv api) : IClassFixture<FabriqueRdv>
{
    private DateTimeOffset Maintenant => api.Horloge.GetUtcNow();

    /// <summary>Le lundi de l'horloge (fixée à un lundi 09h20 par la fabrique), à l'heure dite, plus <paramref name="jours"/>.</summary>
    private DateTimeOffset Le(int jours, int heure, int minute = 0) =>
        new DateTimeOffset(JourClinique.Jour(Maintenant).ToDateTime(new TimeOnly(heure, minute)), TimeSpan.Zero).AddDays(jours);

    private static string Iso(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Jour(DateTimeOffset instant) => instant.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Entre(string version) => $"\"{version}\"";

    /// <summary>Médecin du lundi au samedi, 08h00-12h00 et 14h00-18h00, créneaux de 30 min.</summary>
    private async Task<Medecin> MedecinAsync(bool actif = true)
    {
        var medecin = new Medecin
        {
            Nom = MedecinsDeTest.NomUnique(),
            Prenoms = "Awa",
            Specialite = "Pédiatrie",
            DureeCreneau = 30,
            Horaires = [.. Enumerable.Range(1, 6).SelectMany(j => new[] { new PlageHoraire(j, new(8, 0), new(12, 0)), new PlageHoraire(j, new(14, 0), new(18, 0)) })],
            Actif = actif,
            MotifInactivite = actif ? null : "En congé",
            CreeLe = Maintenant,
        };
        await api.AvecBaseAsync(async db =>
        {
            db.Medecins.Add(medecin);
            await db.SaveChangesAsync();
        });
        return medecin;
    }

    private Task<Patient> PatientAsync() => PatientsDeTest.CreerAsync(api, "Kouassi", $"Aya {PatientsDeTest.Temoin()}");

    /// <summary>RDV écrit directement en base, sans les règles de la prise (un RDV passé, par exemple).</summary>
    private async Task<Rdv> InsererAsync(Medecin medecin, Patient patient, DateTimeOffset debut, StatutRdv statut = StatutRdv.Planifie, int minutes = 30)
    {
        var rdv = new Rdv
        {
            PatientId = patient.Id,
            MedecinId = medecin.Id,
            Debut = debut,
            Fin = debut.AddMinutes(minutes),
            Motif = "Consultation",
            Statut = statut,
            MotifAnnulation = statut == StatutRdv.Annule ? MotifAnnulation.Autre : null,
            CreePar = "Compte de test",
            CreeLe = Maintenant.AddDays(-30),
        };
        await api.AvecBaseAsync(async db =>
        {
            db.RendezVous.Add(rdv);
            await db.SaveChangesAsync();
        });
        return rdv;
    }

    private static object Corps(Guid patientId, Guid medecinId, DateTimeOffset debut, string motif = "Consultation", bool? rappelSms = null) =>
        rappelSms is { } r
            ? new { patientId, medecinId, debut = Iso(debut), motif, precisions = "À jeun", rappelSms = r }
            : new { patientId, medecinId, debut = Iso(debut), motif };

    private static async Task<JsonElement> ProblemeAsync(HttpResponseMessage reponse, HttpStatusCode statut, string? type = null, string? raison = null)
    {
        var probleme = await ClientApi.LireProblemeAsync(reponse, statut);
        if (type is not null) Assert.Equal($"urn:clinirdv:probleme:{type}", probleme.GetProperty("type").GetString());
        if (raison is not null) Assert.Equal(raison, probleme.GetProperty("raison").GetString());
        return probleme;
    }

    /// <summary>Prise qui doit réussir : (RDV lu, ETag).</summary>
    private static async Task<(JsonElement Rdv, string Etag)> PrendreAsync(ClientApi client, string jeton, Guid patientId, Guid medecinId, DateTimeOffset debut)
    {
        using var reponse = await client.PostAsync("/rendez-vous", Corps(patientId, medecinId, debut), jeton);
        var rdv = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.Created);
        return (rdv, ClientApi.Etag(reponse));
    }

    private Task<List<EntreeAudit>> JournalAsync(Guid rdvId) =>
        api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking().Where(e => e.EntiteId == rdvId.ToString()).OrderBy(e => e.Numero).ToListAsync());

    /* ------------------------------------------------------------------ */
    /* Prise                                                               */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Prise_201_avec_etag_location_et_journal()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var debut = Le(1, 10, 30);
        var (compte, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var reponse = await client.PostAsync("/rendez-vous", Corps(patient.Id, medecin.Id, debut, "  Fièvre   persistante ", rappelSms: true), jeton);
            var rdv = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.Created);
            var id = rdv.GetProperty("id").GetGuid();
            Assert.Equal($"/rendez-vous/{id}", reponse.Headers.Location?.OriginalString);
            Assert.Equal(Entre(rdv.GetProperty("version").GetString()!), ClientApi.Etag(reponse));
            Assert.Equal(
                ["id", "patient", "medecin", "debut", "fin", "motif", "precisions", "statut", "motifAnnulation", "commentaireAnnulation",
                 "rappelSms", "creePar", "creeLe", "arriveLe", "version"],
                rdv.EnumerateObject().Select(p => p.Name));
            Assert.Equal((Iso(debut), Iso(debut.AddMinutes(30))), (rdv.GetProperty("debut").GetString(), rdv.GetProperty("fin").GetString()));
            Assert.Equal(("Fièvre persistante", "À jeun", "Planifie", true, "Compte de test"),
                (rdv.GetProperty("motif").GetString(), rdv.GetProperty("precisions").GetString(), rdv.GetProperty("statut").GetString(),
                 rdv.GetProperty("rappelSms").GetBoolean(), rdv.GetProperty("creePar").GetString()));
            Assert.Equal(Iso(Maintenant), rdv.GetProperty("creeLe").GetString());
            Assert.Equal((patient.Id, patient.Telephone, "Femme", "1990-06-12"),
                (rdv.GetProperty("patient").GetProperty("id").GetGuid(), rdv.GetProperty("patient").GetProperty("telephone").GetString(),
                 rdv.GetProperty("patient").GetProperty("sexe").GetString(), rdv.GetProperty("patient").GetProperty("dateNaissance").GetString()));
            Assert.Equal((medecin.Id, "Pédiatrie"),
                (rdv.GetProperty("medecin").GetProperty("id").GetGuid(), rdv.GetProperty("medecin").GetProperty("specialite").GetString()));

            using var lecture = await client.GetAsync($"/rendez-vous/{id}", jeton);
            await ClientApi.LireJsonAsync(lecture, HttpStatusCode.OK);
            Assert.Equal(ClientApi.Etag(reponse), ClientApi.Etag(lecture));

            var entree = Assert.Single(await JournalAsync(id));
            Assert.Equal((TypeAudit.Creation, "Création de RDV", TypeEntite.RendezVous, compte.Id),
                (entree.Type, entree.Action, entree.EntiteType, entree.UtilisateurId!.Value));
            Assert.Equal(FormatRdv.LibelleAudit(patient.Nom, patient.Prenoms, debut), entree.EntiteLibelle);
            Assert.Equal(["Créneau", "Médecin", "Motif", "Précisions", "Rappel SMS demandé"], entree.Changements.Select(c => c.Libelle));
            Assert.Equal(FormatRdv.Creneau(debut, debut.AddMinutes(30)), entree.Changements[0].Apres);
            Assert.Equal($"Dr {medecin.Nom} Awa · Pédiatrie", entree.Changements[1].Apres);
            Assert.Equal("Oui", entree.Changements[4].Apres);
        }
    }

    [Fact]
    public async Task Prise_400_par_champ_puis_patient_et_medecin_inconnus()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            using var vide = await client.PostAsync("/rendez-vous", new { }, jeton);
            var probleme = await ProblemeAsync(vide, HttpStatusCode.BadRequest);
            Assert.Equal("Requête invalide", probleme.GetProperty("title").GetString());
            Assert.Equal(["patientId", "medecinId", "debut", "motif"], probleme.GetProperty("errors").EnumerateObject().Select(p => p.Name));
            Assert.StartsWith("Patient manquant ou invalide. Médecin manquant ou invalide.", probleme.GetProperty("detail").GetString(), StringComparison.Ordinal);

            using var patientInconnu = await client.PostAsync("/rendez-vous", Corps(Guid.NewGuid(), Guid.NewGuid(), Le(1, 10)), jeton);
            Assert.Equal("Ce patient n’existe pas.",
                (await ProblemeAsync(patientInconnu, HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("patientId")[0].GetString());
            using var medecinInconnu = await client.PostAsync("/rendez-vous", Corps(patient.Id, Guid.NewGuid(), Le(1, 10)), jeton);
            Assert.Equal("Ce médecin n’existe pas.",
                (await ProblemeAsync(medecinInconnu, HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("medecinId")[0].GetString());
            Assert.Empty(await api.AvecBaseAsync(db => db.RendezVous.Where(r => r.MedecinId == medecin.Id).ToListAsync()));
        }
    }

    [Fact]
    public async Task Prise_reprogrammation_et_arrivee_refusees_au_medecin_avant_tout_controle()
    {
        var medecin = await MedecinAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: medecin.Id);
        using (client)
        {
            using var prise = await client.PostAsync("/rendez-vous", new { }, jeton);
            await ProblemeAsync(prise, HttpStatusCode.Forbidden);
            using var reprogrammation = await client.PatchAsync("/rendez-vous/abc/creneau", new { }, jeton, null);
            await ProblemeAsync(reprogrammation, HttpStatusCode.Forbidden);
            using var arrivee = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{Guid.NewGuid()}/arrivee", null, jeton, null);
            await ProblemeAsync(arrivee, HttpStatusCode.Forbidden);
            using var retrait = await client.EnvoyerAsync(HttpMethod.Delete, $"/rendez-vous/{Guid.NewGuid()}/arrivee", null, jeton, null);
            await ProblemeAsync(retrait, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Creneau_impossible_422_avec_la_raison()
    {
        var medecin = await MedecinAsync();
        var inactif = await MedecinAsync(actif: false);
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var cas = new (Guid Medecin, DateTimeOffset Debut, string Raison)[]
            {
                (inactif.Id, Le(1, 10), "medecin-inactif"),
                (medecin.Id, Le(0, 9), "creneau-passe"),
                (medecin.Id, Le(6, 10), "creneau-dimanche"),
                (medecin.Id, Le(92, 10), "creneau-trop-loin"),
                (medecin.Id, Le(1, 12, 30), "creneau-hors-horaires"),
                (medecin.Id, Le(1, 10, 10), "creneau-hors-horaires"),
            };
            foreach (var (medecinId, debut, raison) in cas)
            {
                using var reponse = await client.PostAsync("/rendez-vous", Corps(patient.Id, medecinId, debut), jeton);
                var probleme = await ProblemeAsync(reponse, HttpStatusCode.UnprocessableEntity, "creneau-invalide", raison);
                Assert.Equal("Créneau impossible", probleme.GetProperty("title").GetString());
                Assert.Equal(RaisonRefus.Toutes.Single(r => r.Code == raison).Message, probleme.GetProperty("detail").GetString());
            }
        }
    }

    [Fact]
    public async Task Creneau_pris_409_avec_trois_propositions_et_conflit_au_journal()
    {
        var medecin = await MedecinAsync();
        var premier = await PatientAsync();
        var second = await PatientAsync();
        var debut = Le(2, 11);
        var (compte, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            await PrendreAsync(client, jeton, premier.Id, medecin.Id, debut);
            using var reponse = await client.PostAsync("/rendez-vous", Corps(second.Id, medecin.Id, debut), jeton);
            var probleme = await ProblemeAsync(reponse, HttpStatusCode.Conflict, "creneau-pris");
            Assert.Equal(("Créneau déjà pris", "Ce créneau vient d’être pris par un autre rendez-vous."),
                (probleme.GetProperty("title").GetString(), probleme.GetProperty("detail").GetString()));
            var proposes = probleme.GetProperty("creneauxProposes").EnumerateArray().ToList();
            Assert.Equal([Iso(Le(2, 11, 30)), Iso(Le(2, 14)), Iso(Le(2, 14, 30))], proposes.Select(c => c.GetProperty("debut").GetString()));
            Assert.All(proposes, c => Assert.True(c.GetProperty("disponible").GetBoolean()));
            Assert.Equal(Iso(Le(2, 12)), proposes[0].GetProperty("fin").GetString());

            var conflit = await api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking()
                .SingleAsync(e => e.UtilisateurId == compte.Id && e.Type == TypeAudit.Conflit));
            Assert.Equal(("Conflit de créneau", FormatRdv.LibelleConflit(debut, medecin.Nom, "Awa"), (string?)null),
                (conflit.Action, conflit.EntiteLibelle, conflit.EntiteId));
            Assert.DoesNotContain(second.Nom, conflit.EntiteLibelle, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Patient_deja_attendu_ailleurs_409_puis_bout_a_bout_permis()
    {
        var medecin = await MedecinAsync();
        var confrere = await MedecinAsync();
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(1, 9));
            using var reponse = await client.PostAsync("/rendez-vous", Corps(patient.Id, confrere.Id, Le(1, 9)), jeton);
            var probleme = await ProblemeAsync(reponse, HttpStatusCode.Conflict, "patient-indisponible");
            Assert.Equal(("Patient déjà attendu", "Ce patient a déjà un rendez-vous qui chevauche ce créneau."),
                (probleme.GetProperty("title").GetString(), probleme.GetProperty("detail").GetString()));
            await PrendreAsync(client, jeton, patient.Id, confrere.Id, Le(1, 9, 30));   // bout à bout
        }
    }

    /* ------------------------------------------------------------------ */
    /* Anti double réservation                                             */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Prises_simultanees_du_meme_creneau_une_seule_reussit()
    {
        var medecin = await MedecinAsync();
        var patients = new List<Patient>();
        for (var i = 0; i < 6; i++) patients.Add(await PatientAsync());
        var debut = Le(3, 15);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var depart = new SemaphoreSlim(0);
            var envois = patients.Select(async p =>
            {
                await depart.WaitAsync(TestContext.Current.CancellationToken);
                return await client.PostAsync("/rendez-vous", Corps(p.Id, medecin.Id, debut), jeton);
            }).ToList();
            depart.Release(envois.Count);
            var reponses = await Task.WhenAll(envois);
            try
            {
                Assert.Single(reponses, r => r.StatusCode == HttpStatusCode.Created);
                Assert.Equal(5, reponses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
                foreach (var refus in reponses.Where(r => r.StatusCode == HttpStatusCode.Conflict))
                    await ProblemeAsync(refus, HttpStatusCode.Conflict, "creneau-pris");
            }
            finally
            {
                foreach (var r in reponses) r.Dispose();
            }
        }
        Assert.Equal(1, await api.AvecBaseAsync(db => db.RendezVous.CountAsync(r => r.MedecinId == medecin.Id && r.Debut == debut)));
    }

    [Fact]
    public async Task Prises_simultanees_du_meme_patient_chez_plusieurs_medecins_une_seule_reussit()
    {
        var medecins = new List<Medecin>();
        for (var i = 0; i < 6; i++) medecins.Add(await MedecinAsync());
        var patient = await PatientAsync();
        var debut = Le(3, 16);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var reponses = await Task.WhenAll(medecins.Select(m => client.PostAsync("/rendez-vous", Corps(patient.Id, m.Id, debut), jeton)));
            try
            {
                Assert.Single(reponses, r => r.StatusCode == HttpStatusCode.Created);
                foreach (var refus in reponses.Where(r => r.StatusCode != HttpStatusCode.Created))
                    await ProblemeAsync(refus, HttpStatusCode.Conflict, "patient-indisponible");
            }
            finally
            {
                foreach (var r in reponses) r.Dispose();
            }
        }
    }

    [Fact]
    public async Task La_contrainte_d_exclusion_refuse_un_chevauchement_ecrit_directement()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var autre = await PatientAsync();
        await InsererAsync(medecin, patient, Le(4, 10));
        await InsererAsync(medecin, autre, Le(4, 10, 30));                          // bout à bout : permis
        await InsererAsync(medecin, autre, Le(4, 10), StatutRdv.Annule);           // annulé : ne compte pas

        var medecinPris = await Assert.ThrowsAsync<DbUpdateException>(() => InsererAsync(medecin, autre, Le(4, 10, 15), minutes: 10));
        var pg = Assert.IsType<PostgresException>(medecinPris.InnerException);
        Assert.Equal((PostgresErrorCodes.ExclusionViolation, ConfigurationRdv.ExclusionMedecin), (pg.SqlState, pg.ConstraintName));

        var confrere = await MedecinAsync();
        var patientPris = await Assert.ThrowsAsync<DbUpdateException>(() => InsererAsync(confrere, patient, Le(4, 9, 45)));
        Assert.Equal(ConfigurationRdv.ExclusionPatient, Assert.IsType<PostgresException>(patientPris.InnerException).ConstraintName);
    }

    [Fact]
    public async Task Deux_transactions_simultanees_sans_controle_ni_verrou_la_base_n_en_garde_qu_une()
    {
        var medecin = await MedecinAsync();
        var premier = await PatientAsync();
        var second = await PatientAsync();
        var ct = TestContext.Current.CancellationToken;
        await using var scope1 = api.Services.CreateAsyncScope();
        await using var scope2 = api.Services.CreateAsyncScope();
        var db1 = scope1.ServiceProvider.GetRequiredService<CliniRdvDbContext>();
        var db2 = scope2.ServiceProvider.GetRequiredService<CliniRdvDbContext>();
        Rdv Nouveau(Patient p, DateTimeOffset debut) => new()
        {
            PatientId = p.Id, MedecinId = medecin.Id, Debut = debut, Fin = debut.AddMinutes(30), Motif = "Consultation", CreePar = "Compte de test", CreeLe = Maintenant,
        };

        await using var t1 = await db1.Database.BeginTransactionAsync(ct);
        await using var t2 = await db2.Database.BeginTransactionAsync(ct);
        db1.RendezVous.Add(Nouveau(premier, Le(4, 14)));
        await db1.SaveChangesAsync(ct);                       // inséré, pas encore validé
        db2.RendezVous.Add(Nouveau(second, Le(4, 14, 15)));
        var ecriture2 = db2.SaveChangesAsync(ct);             // la contrainte attend la décision de la première transaction
        await Task.Delay(300, ct);
        Assert.False(ecriture2.IsCompleted);
        await t1.CommitAsync(ct);
        var refus = await Assert.ThrowsAsync<DbUpdateException>(() => ecriture2);
        Assert.Equal(PostgresErrorCodes.ExclusionViolation, Assert.IsType<PostgresException>(refus.InnerException).SqlState);
        Assert.Equal(1, await api.AvecBaseAsync(db => db.RendezVous.CountAsync(r => r.MedecinId == medecin.Id)));
    }

    [Fact]
    public async Task Prise_et_reprogrammation_ne_changent_pas_la_version_de_la_fiche_medecin()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var avant = await client.GetAsync($"/medecins/{medecin.Id}", jeton);
            await ClientApi.LireJsonAsync(avant, HttpStatusCode.OK);
            var (rdv, etag) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(2, 9));
            using var deplace = await client.PatchAsync($"/rendez-vous/{rdv.GetProperty("id").GetGuid()}/creneau", new { debut = Iso(Le(2, 10)) }, jeton, etag);
            await ClientApi.LireJsonAsync(deplace, HttpStatusCode.OK);
            using var apres = await client.GetAsync($"/medecins/{medecin.Id}", jeton);
            await ClientApi.LireJsonAsync(apres, HttpStatusCode.OK);
            Assert.Equal(ClientApi.Etag(avant), ClientApi.Etag(apres));
        }
    }

    /* ------------------------------------------------------------------ */
    /* Reprogrammation                                                     */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Reprogrammation_200_journalisee_puis_version_perimee()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var (rdv, etag) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(1, 14));
            var id = rdv.GetProperty("id").GetGuid();
            using var reponse = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = Iso(Le(5, 8, 30)) }, jeton, etag);
            var deplace = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
            Assert.Equal((Iso(Le(5, 8, 30)), Iso(Le(5, 9))), (deplace.GetProperty("debut").GetString(), deplace.GetProperty("fin").GetString()));
            Assert.NotEqual(etag, ClientApi.Etag(reponse));
            Assert.Equal(Entre(deplace.GetProperty("version").GetString()!), ClientApi.Etag(reponse));

            var entree = (await JournalAsync(id))[^1];
            Assert.Equal(("Reprogrammation de RDV", TypeAudit.Modification), (entree.Action, entree.Type));
            Assert.Equal(FormatRdv.LibelleAudit(patient.Nom, patient.Prenoms, Le(5, 8, 30)), entree.EntiteLibelle);
            var creneau = Assert.Single(entree.Changements);
            Assert.Equal((FormatRdv.Creneau(Le(1, 14), Le(1, 14, 30)), FormatRdv.Creneau(Le(5, 8, 30), Le(5, 9))), (creneau.Avant, creneau.Apres));

            using var perimee = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = Iso(Le(5, 9)) }, jeton, etag);
            Assert.Equal("Ce rendez-vous vient d’être modifié sur un autre poste.",
                (await ProblemeAsync(perimee, HttpStatusCode.Conflict, "version-perimee")).GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Reprogrammation_ordre_des_controles()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var autre = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var (rdv, etag) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(1, 15));
            await PrendreAsync(client, jeton, autre.Id, medecin.Id, Le(1, 15, 30));
            var id = rdv.GetProperty("id").GetGuid();

            using var idInvalide = await client.PatchAsync("/rendez-vous/abc/creneau", new { }, jeton, null);
            Assert.Equal("Identifiant de rendez-vous invalide.", (await ProblemeAsync(idInvalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            using var sansIfMatch = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = Iso(Le(1, 16)) }, jeton, null);
            Assert.StartsWith("En-tête If-Match obligatoire", (await ProblemeAsync(sansIfMatch, HttpStatusCode.BadRequest)).GetProperty("detail").GetString(), StringComparison.Ordinal);
            using var debutInvalide = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = "2026-12-08T10:00:00+01:00" }, jeton, etag);
            Assert.Equal(ReglesSaisieRdv.DebutInvalide, (await ProblemeAsync(debutInvalide, HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("debut")[0].GetString());
            using var inconnu = await client.PatchAsync($"/rendez-vous/{Guid.NewGuid()}/creneau", new { debut = Iso(Le(1, 16)) }, jeton, etag);
            await ProblemeAsync(inconnu, HttpStatusCode.NotFound);
            using var identique = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = Iso(Le(1, 15)) }, jeton, etag);
            await ProblemeAsync(identique, HttpStatusCode.UnprocessableEntity, "creneau-invalide", "creneau-identique");
            using var horsHoraires = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = Iso(Le(1, 12)) }, jeton, etag);
            await ProblemeAsync(horsHoraires, HttpStatusCode.UnprocessableEntity, "creneau-invalide", "creneau-hors-horaires");

            // Créneau pris : le RDV déplacé garde le sien, jamais proposé.
            using var pris = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = Iso(Le(1, 15, 30)) }, jeton, etag);
            var proposes = (await ProblemeAsync(pris, HttpStatusCode.Conflict, "creneau-pris")).GetProperty("creneauxProposes");
            Assert.Equal([Iso(Le(1, 16)), Iso(Le(1, 16, 30)), Iso(Le(1, 17))], proposes.EnumerateArray().Select(c => c.GetProperty("debut").GetString()));

            // La demi-heure d'avant est libre : le déplacement passe.
            using var voisin = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut = Iso(Le(1, 14, 30)) }, jeton, etag);
            await ClientApi.LireJsonAsync(voisin, HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Reprogrammation_d_un_rdv_commence_ou_non_planifie_409()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var commence = await InsererAsync(medecin, patient, Le(0, 9));
        var annule = await InsererAsync(medecin, patient, Le(1, 9), StatutRdv.Annule);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var r1 = await client.PatchAsync($"/rendez-vous/{commence.Id}/creneau", new { debut = Iso(Le(1, 10)) }, jeton, Entre(commence.VersionTexte));
            Assert.Equal(RaisonRefus.RdvCommence.Message,
                (await ProblemeAsync(r1, HttpStatusCode.Conflict, "etat-incompatible", "rdv-commence")).GetProperty("detail").GetString());
            using var r2 = await client.PatchAsync($"/rendez-vous/{annule.Id}/creneau", new { debut = Iso(Le(1, 10)) }, jeton, Entre(annule.VersionTexte));
            await ProblemeAsync(r2, HttpStatusCode.Conflict, "etat-incompatible", "statut-non-planifie");
        }
    }

    /* ------------------------------------------------------------------ */
    /* Arrivée, statut, annulation, restauration                           */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Arrivee_le_jour_meme_puis_retrait()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var (rdv, etag) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(0, 16));
            var id = rdv.GetProperty("id").GetGuid();
            using var arrivee = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{id}/arrivee", null, jeton, etag);
            var arrive = await ClientApi.LireJsonAsync(arrivee, HttpStatusCode.OK);
            Assert.Equal((Iso(Maintenant), "Planifie"), (arrive.GetProperty("arriveLe").GetString(), arrive.GetProperty("statut").GetString()));
            var etagArrive = ClientApi.Etag(arrivee);

            using var deja = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{id}/arrivee", null, jeton, etagArrive);
            await ProblemeAsync(deja, HttpStatusCode.Conflict, "etat-incompatible", "deja-arrive");
            using var perimee = await client.EnvoyerAsync(HttpMethod.Delete, $"/rendez-vous/{id}/arrivee", null, jeton, etag);
            await ProblemeAsync(perimee, HttpStatusCode.Conflict, "version-perimee");

            // Patient en salle d'attente : ni absent, ni annulation, ni reprogrammation ; honoré avant l'heure, oui.
            using var absent = await client.PostAsync($"/rendez-vous/{id}/statut", new { statut = "Absent" }, jeton, etagArrive);
            await ProblemeAsync(absent, HttpStatusCode.Conflict, "etat-incompatible", "patient-arrive");

            using var retrait = await client.EnvoyerAsync(HttpMethod.Delete, $"/rendez-vous/{id}/arrivee", null, jeton, etagArrive);
            Assert.Equal(JsonValueKind.Null, (await ClientApi.LireJsonAsync(retrait, HttpStatusCode.OK)).GetProperty("arriveLe").ValueKind);
            using var nonArrive = await client.EnvoyerAsync(HttpMethod.Delete, $"/rendez-vous/{id}/arrivee", null, jeton, ClientApi.Etag(retrait));
            await ProblemeAsync(nonArrive, HttpStatusCode.Conflict, "etat-incompatible", "non-arrive");

            var journal = await JournalAsync(id);
            Assert.Equal(["Création de RDV", "Arrivée du patient", "Arrivée annulée"], journal.Select(e => e.Action));
            Assert.Equal(((string?)null, FormatMedecin.HeureRdv(Maintenant)), (journal[1].Changements[0].Avant, journal[1].Changements[0].Apres));

            var (demain, etagDemain) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(1, 16));
            using var pasAujourdhui = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{demain.GetProperty("id").GetGuid()}/arrivee", null, jeton, etagDemain);
            await ProblemeAsync(pasAujourdhui, HttpStatusCode.Conflict, "etat-incompatible", "pas-aujourdhui");
        }
    }

    [Fact]
    public async Task Statut_honore_puis_restauration_par_son_auteur_une_seule_fois()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var rdv = await InsererAsync(medecin, patient, Le(0, 8));
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var invalide = await client.PostAsync($"/rendez-vous/{rdv.Id}/statut", new { statut = "Annule" }, jeton, Entre(rdv.VersionTexte));
            Assert.Equal(ReglesSaisieRdv.StatutInvalide, (await ProblemeAsync(invalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());

            using var honore = await client.PostAsync($"/rendez-vous/{rdv.Id}/statut", new { statut = "Honore" }, jeton, Entre(rdv.VersionTexte));
            Assert.Equal("Honore", (await ClientApi.LireJsonAsync(honore, HttpStatusCode.OK)).GetProperty("statut").GetString());
            var etagHonore = ClientApi.Etag(honore);
            using var encore = await client.PostAsync($"/rendez-vous/{rdv.Id}/statut", new { statut = "Absent" }, jeton, etagHonore);
            await ProblemeAsync(encore, HttpStatusCode.Conflict, "etat-incompatible", "statut-non-planifie");

            using var restauration = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{rdv.Id}/restauration", null, jeton, etagHonore);
            Assert.Equal("Planifie", (await ClientApi.LireJsonAsync(restauration, HttpStatusCode.OK)).GetProperty("statut").GetString());
            using var deuxieme = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{rdv.Id}/restauration", null, jeton, ClientApi.Etag(restauration));
            await ProblemeAsync(deuxieme, HttpStatusCode.Conflict, "etat-incompatible", "aucun-changement");

            var journal = await JournalAsync(rdv.Id);
            Assert.Equal(["Statut → Honoré", "Changement de statut annulé"], journal.Select(e => e.Action));
            Assert.Equal(("Planifié", "Honoré"), (journal[0].Changements[0].Avant, journal[0].Changements[0].Apres));
            Assert.Equal(("Honoré", "Planifié"), (journal[1].Changements[0].Avant, journal[1].Changements[0].Apres));
            Assert.False(await api.AvecBaseAsync(db => db.ChangementsStatutRdv.AnyAsync(c => c.RendezVousId == rdv.Id)));
        }
    }

    [Fact]
    public async Task Restauration_refusee_a_un_autre_auteur_puis_apres_cinq_minutes()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var rdv = await InsererAsync(medecin, patient, Le(0, 8, 30));
        var (_, auteur, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        var (_, collegue, jetonCollegue) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (auteur)
        using (collegue)
        {
            using var absent = await auteur.PostAsync($"/rendez-vous/{rdv.Id}/statut", new { statut = "Absent" }, jeton, Entre(rdv.VersionTexte));
            await ClientApi.LireJsonAsync(absent, HttpStatusCode.OK);
            var etag = ClientApi.Etag(absent);
            using var autre = await collegue.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{rdv.Id}/restauration", null, jetonCollegue, etag);
            await ProblemeAsync(autre, HttpStatusCode.Conflict, "etat-incompatible", "restauration-autre-auteur");

            api.Horloge.Advance(ReglesRdv.DelaiRestauration + TimeSpan.FromSeconds(1));
            using var expiree = await auteur.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{rdv.Id}/restauration", null, jeton, etag);
            await ProblemeAsync(expiree, HttpStatusCode.Conflict, "etat-incompatible", "restauration-expiree");
        }
    }

    [Fact]
    public async Task Annulation_avec_motif_puis_restauration()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var (rdv, etag) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(2, 15));
            var id = rdv.GetProperty("id").GetGuid();
            using var motifInvalide = await client.PostAsync($"/rendez-vous/{id}/annulation", new { motif = "Fatigue" }, jeton, etag);
            Assert.Equal(ReglesSaisieRdv.MotifAnnulationInvalide, (await ProblemeAsync(motifInvalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            using var absent = await client.PostAsync($"/rendez-vous/{id}/statut", new { statut = "Absent" }, jeton, etag);
            await ProblemeAsync(absent, HttpStatusCode.Conflict, "etat-incompatible", "pas-commence");

            using var annulation = await client.PostAsync($"/rendez-vous/{id}/annulation",
                new { motif = "MedecinIndisponible", commentaire = "  Congé  ", prevenirPatient = true }, jeton, etag);
            var annule = await ClientApi.LireJsonAsync(annulation, HttpStatusCode.OK);
            Assert.Equal(("Annule", "MedecinIndisponible", "Congé"),
                (annule.GetProperty("statut").GetString(), annule.GetProperty("motifAnnulation").GetString(), annule.GetProperty("commentaireAnnulation").GetString()));
            var entree = (await JournalAsync(id))[^1];
            Assert.Equal((TypeAudit.Annulation, "Annulation du RDV"), (entree.Type, entree.Action));
            Assert.Equal(["Annulé", "Médecin indisponible", "Congé", "Oui"], entree.Changements.Select(c => c.Apres));
            Assert.True(await api.AvecBaseAsync(db => db.RendezVous.Where(r => r.Id == id).Select(r => r.PrevenirPatient == true).SingleAsync()));

            using var restauration = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{id}/restauration", null, jeton, ClientApi.Etag(annulation));
            var restaure = await ClientApi.LireJsonAsync(restauration, HttpStatusCode.OK);
            Assert.Equal(("Planifie", JsonValueKind.Null, JsonValueKind.Null),
                (restaure.GetProperty("statut").GetString(), restaure.GetProperty("motifAnnulation").ValueKind, restaure.GetProperty("commentaireAnnulation").ValueKind));
            Assert.Null(await api.AvecBaseAsync(db => db.RendezVous.Where(r => r.Id == id).Select(r => r.PrevenirPatient).SingleAsync()));
            var retour = (await JournalAsync(id))[^1];
            Assert.Equal(["Statut", "Motif d’annulation", "Commentaire"], retour.Changements.Select(c => c.Libelle));
        }
    }

    [Fact]
    public async Task Annulation_retiree_refusee_quand_le_creneau_est_repris()
    {
        var medecin = await MedecinAsync();
        var confrere = await MedecinAsync();
        var patient = await PatientAsync();
        var autre = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            // Même médecin, même instant : la règle (creneau-repris).
            var (rdv, etag) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(3, 9));
            var id = rdv.GetProperty("id").GetGuid();
            using var annulation = await client.PostAsync($"/rendez-vous/{id}/annulation", new { motif = "DemandePatient" }, jeton, etag);
            await ClientApi.LireJsonAsync(annulation, HttpStatusCode.OK);
            await PrendreAsync(client, jeton, autre.Id, medecin.Id, Le(3, 9));
            using var repris = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{id}/restauration", null, jeton, ClientApi.Etag(annulation));
            await ProblemeAsync(repris, HttpStatusCode.Conflict, "etat-incompatible", "creneau-repris");

            // Même patient chez un confrère au même moment : la contrainte d'exclusion tranche (patient-indisponible).
            var (rdv2, etag2) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(3, 10));
            var id2 = rdv2.GetProperty("id").GetGuid();
            using var annulation2 = await client.PostAsync($"/rendez-vous/{id2}/annulation", new { motif = "Autre" }, jeton, etag2);
            await ClientApi.LireJsonAsync(annulation2, HttpStatusCode.OK);
            await PrendreAsync(client, jeton, patient.Id, confrere.Id, Le(3, 10));
            using var indisponible = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{id2}/restauration", null, jeton, ClientApi.Etag(annulation2));
            await ProblemeAsync(indisponible, HttpStatusCode.Conflict, "patient-indisponible");

            // Même médecin, chevauchement sans même instant (RDV écrit en base) : la contrainte, traduite en creneau-repris.
            var (rdv3, etag3) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(3, 11));
            var id3 = rdv3.GetProperty("id").GetGuid();
            using var annulation3 = await client.PostAsync($"/rendez-vous/{id3}/annulation", new { motif = "Autre" }, jeton, etag3);
            await ClientApi.LireJsonAsync(annulation3, HttpStatusCode.OK);
            await InsererAsync(medecin, autre, Le(3, 11, 15));
            using var chevauche = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{id3}/restauration", null, jeton, ClientApi.Etag(annulation3));
            await ProblemeAsync(chevauche, HttpStatusCode.Conflict, "etat-incompatible", "creneau-repris");
            Assert.Equal(StatutRdv.Annule, await api.AvecBaseAsync(db => db.RendezVous.Where(r => r.Id == id3).Select(r => r.Statut).SingleAsync()));
        }
    }

    [Fact]
    public async Task Mutations_ordre_id_puis_if_match_puis_404()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            foreach (var chemin in new[] { "statut", "annulation", "restauration", "arrivee" })
            {
                using var idInvalide = await client.PostAsync($"/rendez-vous/x y/{chemin}", new { }, jeton);
                Assert.Equal("Identifiant de rendez-vous invalide.", (await ProblemeAsync(idInvalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
                using var sansIfMatch = await client.PostAsync($"/rendez-vous/{Guid.NewGuid()}/{chemin}", new { }, jeton);
                Assert.StartsWith("En-tête If-Match", (await ProblemeAsync(sansIfMatch, HttpStatusCode.BadRequest)).GetProperty("detail").GetString(), StringComparison.Ordinal);
            }
            using var inconnu = await client.PostAsync($"/rendez-vous/{Guid.NewGuid()}/statut", new { statut = "Honore" }, jeton, "\"1\"");
            var probleme = await ProblemeAsync(inconnu, HttpStatusCode.NotFound);
            Assert.Equal(("Rendez-vous introuvable", "Ce rendez-vous n’existe pas."),
                (probleme.GetProperty("title").GetString(), probleme.GetProperty("detail").GetString()));
        }
    }

    /* ------------------------------------------------------------------ */
    /* Liste, fiche, créneaux, périmètre du Médecin                        */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Liste_par_periode_triee_tous_statuts_et_parametres_controles()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var autre = await PatientAsync();
        var tard = await InsererAsync(medecin, patient, Le(2, 16));
        var tot = await InsererAsync(medecin, autre, Le(2, 8));
        var annule = await InsererAsync(medecin, autre, Le(3, 8), StatutRdv.Annule);
        await InsererAsync(medecin, patient, Le(5, 8));   // hors période
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var reponse = await client.GetAsync($"/rendez-vous?du={Jour(Le(2, 0))}&au={Jour(Le(4, 0))}&medecinId={medecin.Id}", jeton);
            var liste = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
            Assert.Equal([tot.Id, tard.Id, annule.Id], liste.EnumerateArray().Select(r => r.GetProperty("id").GetGuid()));

            using var tous = await client.GetAsync($"/rendez-vous?du={Jour(Le(2, 0))}&au={Jour(Le(2, 0))}", jeton);
            var ids = (await ClientApi.LireJsonAsync(tous, HttpStatusCode.OK)).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()).ToList();
            Assert.Contains(tot.Id, ids);

            using var trenteEtUn = await client.GetAsync($"/rendez-vous?du={Jour(Le(0, 0))}&au={Jour(Le(30, 0))}&medecinId={medecin.Id}", jeton);
            await ClientApi.LireJsonAsync(trenteEtUn, HttpStatusCode.OK);

            var refus = new Dictionary<string, string>
            {
                ["/rendez-vous"] = "Les paramètres « du » et « au » sont obligatoires, au format AAAA-MM-JJ.",
                ["/rendez-vous?du=2026-12-07&au=2026-13-01"] = "Les paramètres « du » et « au » sont obligatoires, au format AAAA-MM-JJ.",
                ["/rendez-vous?du=2026-12-08&au=2026-12-07"] = "La date « du » doit précéder ou égaler la date « au ».",
                ["/rendez-vous?du=2026-12-01&au=2027-01-01"] = "La période demandée dépasse 31 jours.",
                ["/rendez-vous?du=2026-12-07&au=2026-12-07&medecinId=m-np"] = "Identifiant de médecin invalide.",
            };
            foreach (var (chemin, message) in refus)
            {
                using var r = await client.GetAsync(chemin, jeton);
                Assert.Equal(message, (await ProblemeAsync(r, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            }
        }
    }

    [Fact]
    public async Task Le_medecin_ne_voit_et_ne_change_que_ses_rendez_vous()
    {
        var moi = await MedecinAsync();
        var confrere = await MedecinAsync();
        var patient = await PatientAsync();
        var mien = await InsererAsync(moi, patient, Le(0, 8));
        var sien = await InsererAsync(confrere, patient, Le(0, 9));
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: moi.Id);
        using (client)
        {
            using var liste = await client.GetAsync($"/rendez-vous?du={Jour(Le(0, 0))}&au={Jour(Le(0, 0))}", jeton);
            Assert.Equal([mien.Id], (await ClientApi.LireJsonAsync(liste, HttpStatusCode.OK)).EnumerateArray().Select(r => r.GetProperty("id").GetGuid()));
            using var filtreMoi = await client.GetAsync($"/rendez-vous?du={Jour(Le(0, 0))}&au={Jour(Le(0, 0))}&medecinId={moi.Id}", jeton);
            await ClientApi.LireJsonAsync(filtreMoi, HttpStatusCode.OK);
            using var filtreConfrere = await client.GetAsync($"/rendez-vous?du={Jour(Le(0, 0))}&au={Jour(Le(0, 0))}&medecinId={confrere.Id}", jeton);
            Assert.Equal("Vous ne voyez que vos propres patients et rendez-vous.",
                (await ProblemeAsync(filtreConfrere, HttpStatusCode.Forbidden)).GetProperty("detail").GetString());

            using var lectureSien = await client.GetAsync($"/rendez-vous/{sien.Id}", jeton);
            await ProblemeAsync(lectureSien, HttpStatusCode.Forbidden);
            using var lectureInconnu = await client.GetAsync($"/rendez-vous/{Guid.NewGuid()}", jeton);   // 404 avant 403
            await ProblemeAsync(lectureInconnu, HttpStatusCode.NotFound);
            using var statutSien = await client.PostAsync($"/rendez-vous/{sien.Id}/statut", new { statut = "Honore" }, jeton, "\"0\"");   // 403 avant 409 version
            await ProblemeAsync(statutSien, HttpStatusCode.Forbidden);
            using var annulationSien = await client.PostAsync($"/rendez-vous/{sien.Id}/annulation", new { motif = "Autre" }, jeton, Entre(sien.VersionTexte));
            await ProblemeAsync(annulationSien, HttpStatusCode.Forbidden);

            using var statutMien = await client.PostAsync($"/rendez-vous/{mien.Id}/statut", new { statut = "Honore" }, jeton, Entre(mien.VersionTexte));
            await ClientApi.LireJsonAsync(statutMien, HttpStatusCode.OK);
            using var restaurationMien = await client.EnvoyerAsync(HttpMethod.Post, $"/rendez-vous/{mien.Id}/restauration", null, jeton, ClientApi.Etag(statutMien));
            await ClientApi.LireJsonAsync(restaurationMien, HttpStatusCode.OK);
        }

        var (_, sansFiche, jetonSansFiche) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin);
        using (sansFiche)
        {
            using var liste = await sansFiche.GetAsync($"/rendez-vous?du={Jour(Le(0, 0))}&au={Jour(Le(0, 0))}", jetonSansFiche);
            await ProblemeAsync(liste, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Creneaux_du_jour_d_un_medecin()
    {
        var medecin = await MedecinAsync();
        var inactif = await MedecinAsync(actif: false);
        var confrere = await MedecinAsync();
        var patient = await PatientAsync();
        await InsererAsync(medecin, patient, Le(1, 9));
        await InsererAsync(medecin, patient, Le(1, 10), StatutRdv.Annule);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var reponse = await client.GetAsync($"/medecins/{medecin.Id}/creneaux?date={Jour(Le(1, 0))}", jeton);
            var creneaux = (await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK)).EnumerateArray().ToList();
            Assert.Equal(16, creneaux.Count);
            Assert.Equal(["debut", "fin", "disponible"], creneaux[0].EnumerateObject().Select(p => p.Name));
            Assert.Equal((Iso(Le(1, 8)), Iso(Le(1, 8, 30)), true),
                (creneaux[0].GetProperty("debut").GetString(), creneaux[0].GetProperty("fin").GetString(), creneaux[0].GetProperty("disponible").GetBoolean()));
            Assert.False(creneaux[2].GetProperty("disponible").GetBoolean());   // 09h00
            Assert.True(creneaux[4].GetProperty("disponible").GetBoolean());    // 10h00 : annulé

            using var dimanche = await client.GetAsync($"/medecins/{medecin.Id}/creneaux?date={Jour(Le(6, 0))}", jeton);
            Assert.Empty((await ClientApi.LireJsonAsync(dimanche, HttpStatusCode.OK)).EnumerateArray());
            using var sansDate = await client.GetAsync($"/medecins/{medecin.Id}/creneaux", jeton);
            Assert.Equal("Le paramètre « date » est obligatoire, au format AAAA-MM-JJ.",
                (await ProblemeAsync(sansDate, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            using var idInvalide = await client.GetAsync("/medecins/m-np/creneaux?date=2026-12-07", jeton);
            await ProblemeAsync(idInvalide, HttpStatusCode.BadRequest);
            using var inconnu = await client.GetAsync($"/medecins/{Guid.NewGuid()}/creneaux?date=2026-12-07", jeton);
            await ProblemeAsync(inconnu, HttpStatusCode.NotFound);
            using var reponseInactif = await client.GetAsync($"/medecins/{inactif.Id}/creneaux?date={Jour(Le(1, 0))}", jeton);
            await ProblemeAsync(reponseInactif, HttpStatusCode.UnprocessableEntity, "creneau-invalide", "medecin-inactif");
        }

        var (_, medecinClient, jetonMedecin) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: medecin.Id);
        using (medecinClient)
        {
            using var siens = await medecinClient.GetAsync($"/medecins/{medecin.Id}/creneaux?date={Jour(Le(1, 0))}", jetonMedecin);
            await ClientApi.LireJsonAsync(siens, HttpStatusCode.OK);
            using var duConfrere = await medecinClient.GetAsync($"/medecins/{confrere.Id}/creneaux?date={Jour(Le(1, 0))}", jetonMedecin);
            await ProblemeAsync(duConfrere, HttpStatusCode.Forbidden);
        }
    }

    /* ------------------------------------------------------------------ */
    /* Points d'extension branchés : médecins et patients                  */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Changer_les_horaires_sous_un_rdv_planifie_409_rdv_a_reprogrammer()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var rdv = await InsererAsync(medecin, patient, Le(1, 15));   // mardi 15h00, hors du lundi matin du corps
        await InsererAsync(medecin, patient, Le(-1, 15));                      // passé : ne compte pas
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            using var fiche = await client.GetAsync($"/medecins/{medecin.Id}", jeton);
            await ClientApi.LireJsonAsync(fiche, HttpStatusCode.OK);
            var corps = MedecinsDeTest.Corps();
            using var refus = await client.PatchAsync($"/medecins/{medecin.Id}", corps, jeton, ClientApi.Etag(fiche));
            var probleme = await ProblemeAsync(refus, HttpStatusCode.Conflict, "rdv-a-reprogrammer");
            var aReprogrammer = Assert.Single(probleme.GetProperty("rendezVous").EnumerateArray());
            Assert.Equal((rdv.Id, patient.Telephone),
                (aReprogrammer.GetProperty("id").GetGuid(), aReprogrammer.GetProperty("patient").GetProperty("telephone").GetString()));

            corps["rdvConfirmes"] = new[] { rdv.Id };
            using var confirme = await client.PatchAsync($"/medecins/{medecin.Id}", corps, jeton, ClientApi.Etag(fiche));
            await ClientApi.LireJsonAsync(confirme, HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Patients_reperes_historique_et_perimetre_avec_les_vrais_rdv()
    {
        var medecin = await MedecinAsync();
        var confrere = await MedecinAsync();
        var t = PatientsDeTest.Temoin();
        var patient = await PatientsDeTest.CreerAsync(api, "Bamba", $"Awa {t}");
        var etranger = await PatientsDeTest.CreerAsync(api, "Konan", $"Yves {t}");
        var passe = await InsererAsync(medecin, patient, Le(-7, 9), StatutRdv.Honore);
        await InsererAsync(confrere, etranger, Le(-7, 9), StatutRdv.Honore);
        var (_, secretariat, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (secretariat)
        {
            var (futur, _) = await PrendreAsync(secretariat, jeton, patient.Id, confrere.Id, Le(2, 10));
            using var liste = await secretariat.GetAsync($"/patients?q={t}+bamba", jeton);
            var ligne = (await ClientApi.LireJsonAsync(liste, HttpStatusCode.OK)).GetProperty("items")[0];
            Assert.Equal(passe.Id, ligne.GetProperty("dernierRdv").GetProperty("rendezVousId").GetGuid());
            Assert.Equal(futur.GetProperty("id").GetGuid(), ligne.GetProperty("prochainRdv").GetProperty("rendezVousId").GetGuid());
            using var historique = await secretariat.GetAsync($"/patients/{patient.Id}/historique", jeton);
            Assert.Equal(2, (await ClientApi.LireJsonAsync(historique, HttpStatusCode.OK)).GetProperty("rendezVous").GetArrayLength());
        }

        var (_, cabinet, jetonMedecin) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: medecin.Id);
        using (cabinet)
        {
            using var liste = await cabinet.GetAsync($"/patients?q={t}", jetonMedecin);
            var items = (await ClientApi.LireJsonAsync(liste, HttpStatusCode.OK)).GetProperty("items");
            Assert.Equal([patient.Id], items.EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
            Assert.Equal(JsonValueKind.Null, items[0].GetProperty("prochainRdv").ValueKind);   // celui du confrère ne compte pas
            using var historique = await cabinet.GetAsync($"/patients/{patient.Id}/historique", jetonMedecin);
            Assert.Equal([passe.Id], (await ClientApi.LireJsonAsync(historique, HttpStatusCode.OK)).GetProperty("rendezVous").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()));
            using var fiche = await cabinet.GetAsync($"/patients/{etranger.Id}", jetonMedecin);
            await ProblemeAsync(fiche, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task L_identite_du_patient_suit_le_dossier_sans_changer_la_version_du_rdv()
    {
        var medecin = await MedecinAsync();
        var patient = await PatientAsync();
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var (rdv, etag) = await PrendreAsync(client, jeton, patient.Id, medecin.Id, Le(4, 9));
            var nouveau = PatientsDeTest.Telephone();
            using var modification = await client.PatchAsync($"/patients/{patient.Id}", new { telephone = nouveau, nom = "Coulibaly" }, jeton, Entre(patient.VersionTexte));
            await ClientApi.LireJsonAsync(modification, HttpStatusCode.OK);

            using var lecture = await client.GetAsync($"/rendez-vous/{rdv.GetProperty("id").GetGuid()}", jeton);
            var relu = await ClientApi.LireJsonAsync(lecture, HttpStatusCode.OK);
            Assert.Equal((nouveau, "Coulibaly"), (relu.GetProperty("patient").GetProperty("telephone").GetString(), relu.GetProperty("patient").GetProperty("nom").GetString()));
            Assert.Equal(etag, ClientApi.Etag(lecture));
        }
    }
}

/// <summary>L'API, horloge fixée au lundi qui suit (09h20, comme la démo du front) : des créneaux de la semaine toujours à venir.</summary>
public sealed class FabriqueRdv : FabriqueApi
{
    public FabriqueRdv(BaseDeDonneesTests bd) : base(bd)
    {
        var jour = JourClinique.Jour(Horloge.GetUtcNow()).AddDays(1);
        while (jour.DayOfWeek != DayOfWeek.Monday) jour = jour.AddDays(1);
        Horloge.SetUtcNow(new DateTimeOffset(jour.ToDateTime(new TimeOnly(9, 20)), TimeSpan.Zero));
    }
}
