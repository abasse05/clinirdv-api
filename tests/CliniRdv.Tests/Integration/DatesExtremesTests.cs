using System.Globalization;
using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// Dates aux limites du calendrier (0001-01-01 et 9999-12-31), envoyées à chaque route qui lit une date : jamais 500.
/// « Le lendemain du 31 décembre 9999 » n'existe pas : <c>AddDays(1)</c> y lève une exception.
/// </summary>
public sealed class DatesExtremesTests(FabriqueApi api) : IClassFixture<FabriqueApi>
{
    private static async Task RefuseeAsync(ClientApi client, string jeton, string chemin, string detail)
    {
        using var reponse = await client.GetAsync(chemin, jeton);
        var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.BadRequest);
        Assert.Equal(("Requête invalide", detail), (probleme.GetProperty("title").GetString(), probleme.GetProperty("detail").GetString()));
    }

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("0001-01-01")]
    public async Task Liste_des_rendez_vous_400(string jour)
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client) await RefuseeAsync(client, jeton, $"/rendez-vous?du={jour}&au={jour}", "Les paramètres « du » et « au » sont obligatoires, au format AAAA-MM-JJ.");
    }

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("0001-01-01")]
    public async Task Creneaux_d_un_medecin_400(string jour)
    {
        var medecin = await MedecinsDeTest.CreerAsync(api);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client) await RefuseeAsync(client, jeton, $"/medecins/{medecin.Id}/creneaux?date={jour}", "Le paramètre « date » est obligatoire, au format AAAA-MM-JJ.");
    }

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("0001-01-01")]
    public async Task Statistiques_et_journal_400(string jour)
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            foreach (var periode in new[] { "jour", "semaine", "mois" })
                await RefuseeAsync(client, jeton, $"/statistiques/activite?periode={periode}&date={jour}",
                    "Le paramètre « date » est obligatoire avec « periode », au format AAAA-MM-JJ.");
            await RefuseeAsync(client, jeton, $"/statistiques/activite?du={jour}&au={jour}",
                "Les paramètres « du » et « au » sont obligatoires, au format AAAA-MM-JJ.");
            await RefuseeAsync(client, jeton, $"/audit?du={jour}&au={jour}", "« du » et « au » doivent être des dates AAAA-MM-JJ.");
        }
    }

    /// <summary>Un instant lisible mais impossible à réserver garde le 422 du cahier des charges (passé, ou plus de 90 jours).</summary>
    [Theory]
    [InlineData("9999-12-31T23:59:59.999Z", "creneau-trop-loin")]
    [InlineData("0001-01-01T00:00:00Z", "creneau-passe")]
    public async Task Prise_et_reprogrammation_422(string debut, string raison)
    {
        var medecin = await MedecinsDeTest.CreerAsync(api);
        var patient = await PatientsDeTest.CreerAsync(api, "Kouassi", $"Aya {PatientsDeTest.Temoin()}");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            // Lundi prochain à 09h00, dans les horaires du médecin.
            var lundi = ReglesDemo.Lundi(JourClinique.Jour(api.Horloge.GetUtcNow())).AddDays(7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            using var prise = await client.PostAsync("/rendez-vous",
                new { patientId = patient.Id, medecinId = medecin.Id, debut = $"{lundi}T09:00:00Z", motif = "Contrôle", rappelSms = false }, jeton);
            var id = (await ClientApi.LireJsonAsync(prise, HttpStatusCode.Created)).GetProperty("id").GetGuid();

            using var extreme = await client.PostAsync("/rendez-vous",
                new { patientId = patient.Id, medecinId = medecin.Id, debut, motif = "Contrôle", rappelSms = false }, jeton);
            Assert.Equal(raison, (await ClientApi.LireProblemeAsync(extreme, HttpStatusCode.UnprocessableEntity)).GetProperty("raison").GetString());
            using var deplacement = await client.PatchAsync($"/rendez-vous/{id}/creneau", new { debut }, jeton, ClientApi.Etag(prise));
            Assert.Equal(raison, (await ClientApi.LireProblemeAsync(deplacement, HttpStatusCode.UnprocessableEntity)).GetProperty("raison").GetString());
        }
    }

    [Theory]
    [InlineData("9999-12-31", "La date de naissance ne peut pas être dans le futur.")]
    [InlineData("0001-01-01", null)]
    public async Task Date_de_naissance_400(string date, string? message)
    {
        var patient = await PatientsDeTest.CreerAsync(api, "Kouassi", $"Aya {PatientsDeTest.Temoin()}");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            message ??= $"Vérifiez l’année : plus de {ReglesPatients.AgeMax} ans.";
            using var creation = await client.PostAsync("/patients", PatientsDeTest.Corps("Kouassi", "Aya", date: date), jeton);
            Assert.Equal(message, Erreur(await ClientApi.LireProblemeAsync(creation, HttpStatusCode.BadRequest), "dateNaissance"));
            using var modification = await client.PatchAsync($"/patients/{patient.Id}", new { dateNaissance = date }, jeton,
                string.Create(CultureInfo.InvariantCulture, $"\"{patient.Version}\""));
            Assert.Equal(message, Erreur(await ClientApi.LireProblemeAsync(modification, HttpStatusCode.BadRequest), "dateNaissance"));
        }
    }

    /// <summary>Date de retour : 0001 est passée (400) ; 9999 est une date future valide, enregistrée et relue sans calcul.</summary>
    [Fact]
    public async Task Date_de_retour_d_un_medecin_jamais_500()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            var corps = MedecinsDeTest.Corps();
            corps["actif"] = false;
            corps["motifInactivite"] = "En congé";
            corps["dateRetour"] = "0001-01-01";
            using var passee = await client.PostAsync("/medecins", corps, jeton);
            Assert.Equal("La date de retour doit être postérieure à aujourd’hui.",
                Erreur(await ClientApi.LireProblemeAsync(passee, HttpStatusCode.BadRequest), "dateRetour"));

            corps["dateRetour"] = "9999-12-31";
            using var creation = await client.PostAsync("/medecins", corps, jeton);
            var id = (await ClientApi.LireJsonAsync(creation, HttpStatusCode.Created)).GetProperty("id").GetGuid();
            using var fiche = await client.GetAsync($"/medecins/{id}", jeton);
            Assert.Equal("9999-12-31", (await ClientApi.LireJsonAsync(fiche, HttpStatusCode.OK)).GetProperty("dateRetour").GetString());
            using var statistiques = await client.GetAsync("/statistiques/activite?periode=jour&date=2043-01-07", jeton);
            await ClientApi.LireJsonAsync(statistiques, HttpStatusCode.OK);
        }
    }

    private static string? Erreur(JsonElement probleme, string champ) => probleme.GetProperty("errors").GetProperty(champ)[0].GetString();
}
