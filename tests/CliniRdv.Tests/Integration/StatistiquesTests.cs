using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Demo;
using Microsoft.Extensions.DependencyInjection;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// GET /statistiques/activite sur la base commune. Les autres classes y écrivent en parallèle : chaque test compte dans un
/// mois de 2041 qu'il est seul à utiliser, avec ses propres médecins.
/// </summary>
public sealed class StatistiquesTests(FabriqueApi api) : IClassFixture<FabriqueApi>
{
    private const string Route = "/statistiques/activite";

    private static DateTimeOffset Instant(string iso) => DateTimeOffset.Parse(iso, System.Globalization.CultureInfo.InvariantCulture);

    private static Rdv Rdv(Guid patient, Medecin medecin, string debut, StatutRdv statut = StatutRdv.Planifie) => new()
    {
        PatientId = patient,
        MedecinId = medecin.Id,
        Debut = Instant(debut),
        Fin = Instant(debut).AddMinutes(30),
        Motif = "Consultation",
        Statut = statut,
        MotifAnnulation = statut == StatutRdv.Annule ? MotifAnnulation.DemandePatient : null,
        CreePar = "Compte de test",
        CreeLe = Instant("2026-12-01T08:00:00Z"),
    };

    private Task AjouterAsync(params Rdv[] rdvs) => api.AvecBaseAsync(async db =>
    {
        db.RendezVous.AddRange(rdvs);
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task Droits_401_puis_403_avant_tout_400()
    {
        using var anonyme = api.Client();
        using var sansJeton = await anonyme.GetAsync(Route);
        await ClientApi.LireProblemeAsync(sansJeton, HttpStatusCode.Unauthorized);
        foreach (var role in new[] { Role.Secretaire, Role.Medecin })
        {
            var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, role);
            using (client)
            using (var reponse = await client.GetAsync(Route + "?periode=annee", jeton))
            {
                var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Forbidden);
                Assert.Equal("Vous n’avez pas accès à cet élément.", probleme.GetProperty("detail").GetString());
            }
        }
        var (_, temporaire, jetonTemporaire) = await ComptesDeTest.ConnecterAsync(api, Role.Admin, temporaire: true);
        using (temporaire)
        using (var reponse = await temporaire.GetAsync(Route + "?periode=jour&date=2041-01-07", jetonTemporaire))
        {
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Forbidden);
            Assert.Equal("urn:clinirdv:probleme:mot-de-passe-a-changer", probleme.GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task Parametres_invalides_400()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        foreach (var requete in new[] { "", "?periode=annee&date=2041-01-07", "?periode=jour", "?periode=jour&date=2041-02-30", "?date=2041-01-07",
            "?periode=semaine&date=2041-01-07&du=2041-01-07", "?du=2041-01-01&au=2041-02-01", "?du=2041-01-08&au=2041-01-07", "?periode=mois&date=9999-12-31" })
        {
            using var reponse = await client.GetAsync(Route + requete, jeton);
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.BadRequest);
            Assert.Equal("Requête invalide", probleme.GetProperty("title").GetString());
        }
    }

    [Fact]
    public async Task Semaine_agregats_bornes_medecins_et_nouveaux_patients()
    {
        // Lundi 7 janvier 2041. Médecins : deux actifs, un inactif avec RDV, un inactif sans RDV.
        var chargee = await MedecinsDeTest.CreerAsync(api, nom: "Zz" + MedecinsDeTest.NomUnique());
        var autre = await MedecinsDeTest.CreerAsync(api);
        var parti = await MedecinsDeTest.CreerAsync(api, actif: false);
        var absent = await MedecinsDeTest.CreerAsync(api, actif: false);
        var patient = await PatientsDeTest.CreerAsync(api, "Zadi", "Prisca", creeLe: Instant("2041-01-07T00:00:00Z"));
        await PatientsDeTest.CreerAsync(api, "Zadi", "Awa", creeLe: Instant("2041-01-12T23:59:59Z"));
        await PatientsDeTest.CreerAsync(api, "Zadi", "Hors", creeLe: Instant("2041-01-13T00:00:00Z"));
        await AjouterAsync(
            Rdv(patient.Id, chargee, "2041-01-07T00:00:00Z"),                          // borne basse incluse
            Rdv(patient.Id, chargee, "2041-01-08T10:00:00Z", StatutRdv.Annule),
            Rdv(patient.Id, chargee, "2041-01-12T23:59:59Z", StatutRdv.Honore),        // borne haute incluse
            Rdv(patient.Id, autre, "2041-01-08T10:00:00Z", StatutRdv.Absent),
            Rdv(patient.Id, parti, "2041-01-09T10:00:00Z"),
            Rdv(patient.Id, chargee, "2041-01-14T00:00:00Z"),                          // semaine suivante
            Rdv(patient.Id, chargee, "2040-12-31T00:00:00Z"),                          // lundi de la semaine précédente
            Rdv(patient.Id, chargee, "2041-01-05T09:00:00Z", StatutRdv.Annule));       // et son samedi

        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        using var reponse = await client.GetAsync(Route + "?periode=semaine&date=2041-01-13", jeton); // dimanche : même semaine
        var s = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
        Assert.Equal(["du", "au", "total", "parStatut", "aRenseigner", "periodePrecedente", "parJour", "parHeure", "parMedecin", "medecins", "nouveauxPatients"],
            s.EnumerateObject().Select(p => p.Name));
        Assert.Equal(("2041-01-07", "2041-01-12", 5), (s.GetProperty("du").GetString(), s.GetProperty("au").GetString(), s.GetProperty("total").GetInt32()));
        Assert.Equal("""{"Planifie":2,"Honore":1,"Annule":1,"Absent":1}""", s.GetProperty("parStatut").GetRawText());
        Assert.Equal("""{"du":"2040-12-31","au":"2041-01-05","total":2}""", s.GetProperty("periodePrecedente").GetRawText());
        Assert.Equal([1, 2, 1, 0, 0, 1], s.GetProperty("parJour").EnumerateArray().Select(j => j.GetProperty("total").GetInt32()));
        Assert.Equal(JsonValueKind.Null, s.GetProperty("parHeure").ValueKind);
        Assert.Equal(0, s.GetProperty("aRenseigner").GetInt32());
        Assert.Equal(2, s.GetProperty("nouveauxPatients").GetInt32());

        // Total décroissant, puis nom (« Zz… » a 3 RDV : première malgré son nom) ; l'inactif sans RDV n'y est pas.
        var parMedecin = s.GetProperty("parMedecin").EnumerateArray()
            .Select(m => (Id: m.GetProperty("medecin").GetProperty("id").GetGuid(), Total: m.GetProperty("total").GetInt32(), Annules: m.GetProperty("annules").GetInt32())).ToList();
        Assert.Equal((chargee.Id, 3, 1), parMedecin[0]);
        Assert.Equal(new[] { autre, parti }.OrderBy(m => m.Nom, Noms.Francais).Select(m => (m.Id, 1, 0)), parMedecin.Skip(1).Take(2));
        Assert.All(parMedecin.Skip(3), m => Assert.Equal(0, m.Total));
        Assert.DoesNotContain(parMedecin, m => m.Id == absent.Id);

        var medecins = s.GetProperty("medecins");
        var inactifs = medecins.GetProperty("inactifs").EnumerateArray().ToList();
        Assert.Equal(medecins.GetProperty("total").GetInt32(), medecins.GetProperty("actifs").GetInt32() + inactifs.Count);
        Assert.Equal("En congé", inactifs.Single(i => i.GetProperty("medecin").GetProperty("id").GetGuid() == absent.Id).GetProperty("motif").GetString());
        Assert.DoesNotContain("Zadi", s.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Jour_par_heure_elargi_et_dimanche_a_zero()
    {
        var medecin = await MedecinsDeTest.CreerAsync(api);
        var patient = await PatientsDeTest.CreerAsync(api, "Zadi", "Jour");
        await AjouterAsync(Rdv(patient.Id, medecin, "2041-03-04T06:30:00Z"), Rdv(patient.Id, medecin, "2041-03-04T08:59:00Z"),
            Rdv(patient.Id, medecin, "2041-03-04T18:00:00Z"));
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;

        using var jour = await client.GetAsync(Route + "?periode=jour&date=2041-03-04", jeton);
        var heures = (await ClientApi.LireJsonAsync(jour, HttpStatusCode.OK)).GetProperty("parHeure").EnumerateArray()
            .ToDictionary(h => h.GetProperty("heure").GetString()!, h => h.GetProperty("total").GetInt32());
        Assert.Equal(13, heures.Count);
        Assert.Equal((1, 0, 1, 1), (heures["06:00"], heures["07:00"], heures["08:00"], heures["18:00"]));

        using var dimanche = await client.GetAsync(Route + "?du=2041-03-10&au=2041-03-10", jeton);
        var d = await ClientApi.LireJsonAsync(dimanche, HttpStatusCode.OK);
        Assert.Equal((0, 0, 9), (d.GetProperty("total").GetInt32(), d.GetProperty("parJour").GetArrayLength(), d.GetProperty("parHeure").GetArrayLength()));
    }

    [Fact]
    public async Task A_renseigner_seulement_les_planifies_dont_le_debut_est_passe()
    {
        // Il y a cinq ans, dans une semaine à part : tous les débuts sont passés.
        var medecin = await MedecinsDeTest.CreerAsync(api);
        var patient = await PatientsDeTest.CreerAsync(api, "Zadi", "Passe");
        await AjouterAsync(Rdv(patient.Id, medecin, "2021-06-07T09:00:00Z"), Rdv(patient.Id, medecin, "2021-06-07T10:00:00Z", StatutRdv.Honore),
            Rdv(patient.Id, medecin, "2021-06-07T11:00:00Z", StatutRdv.Annule));
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        using var reponse = await client.GetAsync(Route + "?periode=jour&date=2021-06-07", jeton);
        var s = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
        Assert.Equal((3, 1), (s.GetProperty("total").GetInt32(), s.GetProperty("aRenseigner").GetInt32()));
    }
}

/// <summary>
/// Statistiques et démo vivante : l'horloge part du « maintenant » de la démo du front (lundi 7 décembre 2026, 09h20), puis
/// avance d'une semaine. Les chiffres attendus sont ceux de tests-stats.sh et de regles-statistiques.md § 4.
/// </summary>
public sealed class StatistiquesDemoTests(FabriqueDemoSemaine50 api) : IClassFixture<FabriqueDemoSemaine50>
{
    private static async Task<JsonElement> LireAsync(ClientApi client, string jeton, string requete)
    {
        using var reponse = await client.GetAsync("/statistiques/activite" + requete, jeton);
        return await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
    }

    private static IEnumerable<int> Totaux(JsonElement s, string champ) => s.GetProperty(champ).EnumerateArray().Select(x => x.GetProperty("total").GetInt32());

    /// <summary>Semaine et jour de <paramref name="lundi"/>, à 09h20 : les mêmes chiffres quelle que soit la semaine.</summary>
    private async Task VerifierSemaineAsync(DateOnly lundi)
    {
        using var client = api.Client();
        var admin = (await client.ConnecterAsync("s.kouadio@lespalmiers.ci", SeedDemo.MotDePasseDemo)).Jetons.JetonAcces;
        var semaine = await LireAsync(client, admin, $"?periode=semaine&date={lundi:yyyy-MM-dd}");
        Assert.Equal((69, 61), (semaine.GetProperty("total").GetInt32(), semaine.GetProperty("periodePrecedente").GetProperty("total").GetInt32()));
        Assert.Equal([19, 15, 10, 16, 6, 3], Totaux(semaine, "parJour"));
        Assert.Equal([("N’Guessan", 26, 3), ("Koné", 17, 2), ("Yao", 11, 1), ("Bamba", 9, 3), ("Kambiré", 6, 0)],
            semaine.GetProperty("parMedecin").EnumerateArray().Select(m => (m.GetProperty("medecin").GetProperty("nom").GetString()!,
                m.GetProperty("total").GetInt32(), m.GetProperty("annules").GetInt32())));
        // Front : 55 planifiés et 2 absents. Ces deux RDV de 09h00 sont encore en cours à 09h20 : le recalage (lot 4) les
        // garde Planifiés, et leur début est passé, donc « à renseigner ».
        Assert.Equal("""{"Planifie":57,"Honore":3,"Annule":9,"Absent":0}""", semaine.GetProperty("parStatut").GetRawText());
        Assert.Equal(2, semaine.GetProperty("aRenseigner").GetInt32());
        Assert.Equal("En congé jusqu’au lundi 14 décembre",
            Assert.Single(semaine.GetProperty("medecins").GetProperty("inactifs").EnumerateArray()).GetProperty("motif").GetString());

        var jour = await LireAsync(client, admin, $"?periode=jour&date={lundi:yyyy-MM-dd}");
        Assert.Equal((19, 13), (jour.GetProperty("total").GetInt32(), jour.GetProperty("periodePrecedente").GetProperty("total").GetInt32()));
        Assert.Equal([3, 4, 3, 2, 0, 0, 3, 2, 2], Totaux(jour, "parHeure"));

        // Périmètre des autres tableaux de bord : la liste des RDV de chaque médecin redonne sa ligne de parMedecin.
        var plage = $"/rendez-vous?du={lundi:yyyy-MM-dd}&au={lundi.AddDays(5):yyyy-MM-dd}";
        foreach (var (email, total, annules) in new[] { ("secretariat@lespalmiers.ci", 69, 9), ("n.paul@lespalmiers.ci", 26, 3),
            ("k.yao@lespalmiers.ci", 11, 1), ("f.bamba@lespalmiers.ci", 9, 3) })
        {
            var jeton = (await client.ConnecterAsync(email, SeedDemo.MotDePasseDemo)).Jetons.JetonAcces;
            using var reponse = await client.GetAsync(plage, jeton);
            var rdvs = (await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK)).EnumerateArray().ToList();
            Assert.Equal((total, annules), (rdvs.Count, rdvs.Count(r => r.GetProperty("statut").GetString() == "Annule")));
        }
    }

    /// <summary>Un seul test : l'horloge n'avance que dans un sens.</summary>
    [Fact]
    public async Task Memes_chiffres_que_le_front_puis_la_semaine_suivante_apres_recalage()
    {
        await VerifierSemaineAsync(new(2026, 12, 7));
        using (var client = api.Client())
        {
            var admin = (await client.ConnecterAsync("s.kouadio@lespalmiers.ci", SeedDemo.MotDePasseDemo)).Jetons.JetonAcces;
            var decembre = await LireAsync(client, admin, "?periode=mois&date=2026-12-07");
            Assert.Equal((158, 222, 7), (decembre.GetProperty("total").GetInt32(),
                decembre.GetProperty("periodePrecedente").GetProperty("total").GetInt32(), decembre.GetProperty("nouveauxPatients").GetInt32()));
            var novembre = await LireAsync(client, admin, "?periode=mois&date=2026-11-15");
            Assert.Equal("""{"Planifie":0,"Honore":180,"Annule":27,"Absent":15}""", novembre.GetProperty("parStatut").GetRawText());
            Assert.Equal(3, (await LireAsync(client, admin, "?periode=semaine&date=2026-12-07")).GetProperty("nouveauxPatients").GetInt32());
        }

        api.Horloge.Advance(TimeSpan.FromDays(7));
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var resultat = await scope.ServiceProvider.GetRequiredService<ReinitialisationDemo>().ExecuterAsync(false, TestContext.Current.CancellationToken);
            Assert.Equal(new ResultatReinitialisationDemo.Reinitialisee(381, 0, new(2026, 12, 14)), resultat);
        }
        await VerifierSemaineAsync(new(2026, 12, 14));
    }
}

/// <summary>Démo activée, sur sa propre base, à l'instant de la démo du front (<c>INSTANT_DEMO</c>).</summary>
public sealed class FabriqueDemoSemaine50 : FabriqueDemo
{
    protected override DateTimeOffset Depart => new(2026, 12, 7, 9, 20, 0, TimeSpan.Zero);
}
