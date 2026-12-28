using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.RendezVous;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// Dossiers patients (regles-patients.md) : liste, recherche et pagination, fiche, historique, création et modification
/// avec doublons possibles, droits par rôle, journal. Reprend les cas de scripts/verif/tests-patients.sh du front.
/// </summary>
public sealed class PatientsTests(FabriquePatients api) : IClassFixture<FabriquePatients>
{
    private const string TypeDoublon = "urn:clinirdv:probleme:doublon-possible";
    private const string TypeVersionPerimee = "urn:clinirdv:probleme:version-perimee";

    private static readonly string[] ChampsPatient =
        ["id", "numeroDossier", "nom", "prenoms", "sexe", "dateNaissance", "telephone", "adresse", "creeLe", "creePar", "version"];

    private Task<List<EntreeAudit>> JournalAsync(Guid patientId) =>
        api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking().Where(e => e.EntiteId == patientId.ToString()).OrderBy(e => e.Numero).ToListAsync());

    private static string Q(string texte) => Uri.EscapeDataString(texte);

    private static async Task<List<string>> IdsAsync(ClientApi client, string jeton, string chemin)
    {
        using var reponse = await client.GetAsync(chemin, jeton);
        var page = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
        return [.. page.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetString()!)];
    }

    private static async Task<(Guid Id, string Version, JsonElement Corps)> CreerParApiAsync(ClientApi client, string jeton, Dictionary<string, object?> corps)
    {
        using var reponse = await client.PostAsync("/patients", corps, jeton);
        var patient = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.Created);
        return (patient.GetProperty("id").GetGuid(), patient.GetProperty("version").GetString()!, patient);
    }

    /* ------------------------------------------------------------------ */
    /* Création et doublons (§ 3 et 4)                                     */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Creation_201_avec_la_forme_du_front_ETag_Location_et_journal()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var temoin = PatientsDeTest.Temoin();
            var telephone = PatientsDeTest.Telephone();
            var local = telephone[4..];
            var corps = PatientsDeTest.Corps("  Konan ", $"Affoué  Grâce {temoin}", $"{local[..2]} {local[2..4]} {local[4..6]} {local[6..8]} {local[8..]}",
                adresse: " Cocody   Angré ");
            using var reponse = await client.PostAsync("/patients", corps, jeton);
            var patient = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.Created);

            Assert.Equal(ChampsPatient, patient.EnumerateObject().Select(p => p.Name));
            var id = patient.GetProperty("id").GetGuid();
            Assert.Equal("Konan", patient.GetProperty("nom").GetString());
            Assert.Equal($"Affoué Grâce {temoin}", patient.GetProperty("prenoms").GetString());
            Assert.Equal("Femme", patient.GetProperty("sexe").GetString());
            Assert.Equal("1990-06-12", patient.GetProperty("dateNaissance").GetString());
            Assert.Equal(telephone, patient.GetProperty("telephone").GetString());
            Assert.Equal("Cocody Angré", patient.GetProperty("adresse").GetString());
            Assert.Equal("Compte de test", patient.GetProperty("creePar").GetString());
            Assert.Matches("^P-[0-9]{5,}$", patient.GetProperty("numeroDossier").GetString());
            Assert.EndsWith("Z", patient.GetProperty("creeLe").GetString());
            Assert.Equal($"\"{patient.GetProperty("version").GetString()}\"", ClientApi.Etag(reponse));
            Assert.Equal($"/patients/{id}", reponse.Headers.Location?.ToString());

            var entree = Assert.Single(await JournalAsync(id));
            Assert.Equal(TypeAudit.Creation, entree.Type);
            Assert.Equal("Création de patient", entree.Action);
            Assert.Equal(TypeEntite.Patient, entree.EntiteType);
            Assert.Equal($"Konan Affoué Grâce {temoin} · n° {patient.GetProperty("numeroDossier").GetString()}", entree.EntiteLibelle);
            Assert.Equal(["nom", "prenoms", "sexe", "dateNaissance", "telephone", "adresse"], entree.Changements.Select(c => c.Champ));
            Assert.All(entree.Changements, c => Assert.Null(c.Avant));
            Assert.Equal("12/06/1990", entree.Changements[3].Apres);
            Assert.Equal($"+225 {local[..2]} {local[2..4]} {local[4..6]} {local[6..8]} {local[8..]}", entree.Changements[4].Apres);
        }
    }

    [Fact]
    public async Task Le_medecin_ne_cree_ni_ne_modifie_403_avant_toute_validation()
    {
        var fiche = await MedecinsDeTest.CreerAsync(api);
        var patient = await PatientsDeTest.CreerAsync(api, "Konan", "Awa");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: fiche.Id);
        using (client)
        {
            using var creation = await client.PostAsync("/patients", new { }, jeton);
            await ClientApi.LireProblemeAsync(creation, HttpStatusCode.Forbidden);
            using var modification = await client.PatchAsync($"/patients/{patient.Id}", new { adresse = "Bingerville" }, jeton, null);
            await ClientApi.LireProblemeAsync(modification, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Creation_400_corps_validation_par_champ_et_doublonsConfirmes()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var nonJson = await client.Http.SendAsync(new HttpRequestMessage(HttpMethod.Post, "/patients")
            {
                Content = new StringContent("pas du json", System.Text.Encoding.UTF8, "application/json"),
                Headers = { Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", jeton) },
            }, TestContext.Current.CancellationToken);
            await ClientApi.LireProblemeAsync(nonJson, HttpStatusCode.BadRequest);

            using var vide = await client.PostAsync("/patients", new { }, jeton);
            var probleme = await ClientApi.LireProblemeAsync(vide, HttpStatusCode.BadRequest);
            Assert.Equal("Saisie invalide", probleme.GetProperty("title").GetString());
            Assert.Equal("Vérifiez : nom, prénoms, sexe, date de naissance, téléphone.", probleme.GetProperty("detail").GetString());
            Assert.Equal(["nom", "prenoms", "sexe", "dateNaissance", "telephone"], probleme.GetProperty("errors").EnumerateObject().Select(p => p.Name));

            using var onzeChiffres = await client.PostAsync("/patients", PatientsDeTest.Corps("Yao", "Ella", "07 08 12 34 567"), jeton);
            var erreurs = (await ClientApi.LireProblemeAsync(onzeChiffres, HttpStatusCode.BadRequest)).GetProperty("errors");
            Assert.Equal("Le numéro doit comporter 10 chiffres.", erreurs.GetProperty("telephone")[0].GetString());

            var demain = DateOnly.FromDateTime(api.Horloge.GetUtcNow().UtcDateTime.AddDays(1)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            using var futur = await client.PostAsync("/patients", PatientsDeTest.Corps("Yao", "Ella", date: demain), jeton);
            Assert.Equal("La date de naissance ne peut pas être dans le futur.",
                (await ClientApi.LireProblemeAsync(futur, HttpStatusCode.BadRequest)).GetProperty("errors").GetProperty("dateNaissance")[0].GetString());

            var malForme = PatientsDeTest.Corps("Yao", "Ella");
            malForme["doublonsConfirmes"] = "p-412";
            using var confirmes = await client.PostAsync("/patients", malForme, jeton);
            Assert.Equal("« doublonsConfirmes » doit être une liste d’identifiants de patients.",
                (await ClientApi.LireProblemeAsync(confirmes, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Doublon_d_identite_409_puis_creer_quand_meme_journalise()
    {
        var temoin = PatientsDeTest.Temoin();
        var existant = await PatientsDeTest.CreerAsync(api, "Kouassi", $"Aya {temoin}", date: "1981-03-14");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var corps = PatientsDeTest.Corps("KOUASSI", $"aya {temoin.ToUpperInvariant()}", date: "1981-03-14");
            using var refus = await client.PostAsync("/patients", corps, jeton);
            var probleme = await ClientApi.LireProblemeAsync(refus, HttpStatusCode.Conflict);
            Assert.Equal(TypeDoublon, probleme.GetProperty("type").GetString());
            Assert.Equal("Doublon possible", probleme.GetProperty("title").GetString());
            Assert.Equal("Un patient existant ressemble à ce dossier. Vérifiez avant d’enregistrer.", probleme.GetProperty("detail").GetString());
            var doublon = Assert.Single(probleme.GetProperty("doublons").EnumerateArray());
            Assert.Equal(["id", "numeroDossier", "nom", "prenoms", "sexe", "dateNaissance", "telephone", "motifs"], doublon.EnumerateObject().Select(p => p.Name));
            Assert.Equal(existant.Id, doublon.GetProperty("id").GetGuid());
            Assert.Equal("""["identite"]""", doublon.GetProperty("motifs").GetRawText());

            corps["doublonsConfirmes"] = new[] { Guid.NewGuid().ToString() };
            using var incomplete = await client.PostAsync("/patients", corps, jeton);
            await ClientApi.LireProblemeAsync(incomplete, HttpStatusCode.Conflict);

            corps["doublonsConfirmes"] = new[] { existant.Id.ToString() };
            var (id, _, cree) = await CreerParApiAsync(client, jeton, corps);
            Assert.Equal("KOUASSI", cree.GetProperty("nom").GetString());

            var entree = Assert.Single(await JournalAsync(id));
            Assert.Equal("Création de patient malgré un doublon possible", entree.Action);
            var ligne = entree.Changements.Single(c => c.Champ == "doublonsConfirmes");
            Assert.Equal("Doublon possible confirmé", ligne.Libelle);
            Assert.Equal($"{existant.NumeroDossier} (mêmes nom, prénoms et date de naissance)", ligne.Apres);
        }
    }

    [Fact]
    public async Task Doublon_de_telephone_saisi_autrement_et_ordre_des_doublons()
    {
        var temoin = PatientsDeTest.Temoin();
        var telephone = PatientsDeTest.Telephone();
        var memeTelephone = await PatientsDeTest.CreerAsync(api, "Traoré", $"Ibrahim {temoin}", telephone);
        var lesDeux = await PatientsDeTest.CreerAsync(api, "Zadi", $"Paul {temoin}", telephone, date: "1980-01-01");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var local = telephone[4..];
            using var reponse = await client.PostAsync("/patients",
                PatientsDeTest.Corps("Zadi", $"Paul {temoin}", $"+225 {local[..2]} {local[2..4]} {local[4..]}", date: "1980-01-01"), jeton);
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Conflict);
            Assert.Equal("2 patients existants ressemblent à ce dossier. Vérifiez avant d’enregistrer.", probleme.GetProperty("detail").GetString());
            var doublons = probleme.GetProperty("doublons").EnumerateArray().ToList();
            Assert.Equal([lesDeux.Id, memeTelephone.Id], doublons.Select(d => d.GetProperty("id").GetGuid()));
            Assert.Equal("""["telephone","identite"]""", doublons[0].GetProperty("motifs").GetRawText());
            Assert.Equal("""["telephone"]""", doublons[1].GetProperty("motifs").GetRawText());
        }
    }

    /* ------------------------------------------------------------------ */
    /* Liste et recherche (§ 1)                                            */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Liste_sans_jeton_401()
    {
        using var client = api.Client();
        using var reponse = await client.GetAsync("/patients");
        await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Recherche_par_debut_de_mot_sans_accent_ni_casse_ni_apostrophe()
    {
        var t = PatientsDeTest.Temoin();
        var kouassi = await PatientsDeTest.CreerAsync(api, "Kouassi", $"Aya {t}");
        var kouame = await PatientsDeTest.CreerAsync(api, "Kouamé", $"Nadège {t}");
        var kouadio = await PatientsDeTest.CreerAsync(api, "Kouadio", $"Emmanuel {t}");
        await PatientsDeTest.CreerAsync(api, "Konan", $"Affoué {t}");
        var nguessan = await PatientsDeTest.CreerAsync(api, "N’Guessan", $"Kouassi Affoué Marie-Laure {t}");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            async Task<List<string>> Chercher(string q) => await IdsAsync(client, jeton, $"/patients?taille=50&q={Q(q)}");
            Assert.Equal(new[] { kouadio.Id, kouame.Id, kouassi.Id, nguessan.Id }.Select(i => i.ToString()), await Chercher($"kou {t}"));
            Assert.Equal([kouassi.Id.ToString()], await Chercher($"aya KOU {t}"));
            Assert.Equal([nguessan.Id.ToString()], await Chercher($"nguess {t}"));
            Assert.Equal([nguessan.Id.ToString()], await Chercher($"{t} laure"));
            Assert.Equal([nguessan.Id.ToString()], await Chercher($"N'Guessan affoue {t}"));
            Assert.Equal([kouame.Id.ToString()], await Chercher($"  KOUAME   {t.ToUpperInvariant()} "));
            Assert.Empty(await Chercher($"ouassi {t}"));          // milieu de mot : non
            Assert.Empty(await Chercher($"kou% {t}"));            // « % » est un caractère, pas un joker
            Assert.Empty(await Chercher($"k_u {t}"));
        }
    }

    [Fact]
    public async Task Recherche_par_chiffres_du_telephone()
    {
        var telephone = PatientsDeTest.Telephone();
        var patient = await PatientsDeTest.CreerAsync(api, "Diabaté", "Awa", telephone);
        var local = telephone[4..];       // 07xxxxxxxx
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            async Task<List<string>> Chercher(string q) => await IdsAsync(client, jeton, $"/patients?taille=50&q={Q(q)}");
            var id = patient.Id.ToString();
            Assert.Contains(id, await Chercher($"{local[2..4]} {local[4..6]} {local[6..8]} {local[8..]}"));
            Assert.Contains(id, await Chercher($"+225 {local[..2]} {local[2..4]} {local[4..6]} {local[6..]}"));
            Assert.Contains(id, await Chercher($"225{local}"));                      // plus de 10 chiffres : indicatif retiré
            Assert.Contains(id, await Chercher($"{local[2..5]}.{local[5..8]}-{local[8..]}"));
            Assert.DoesNotContain(id, await Chercher($"{local[2..5]}{local[6..]}"));   // pas une suite du numéro
        }
    }

    [Fact]
    public async Task Tri_francais_sans_accent_ni_casse_puis_numero_et_pagination()
    {
        var t = PatientsDeTest.Temoin();
        var ezan = await PatientsDeTest.CreerAsync(api, "Ezan", $"Marc {t}");
        var ebene = await PatientsDeTest.CreerAsync(api, "Ébène", $"Luc {t}");
        var akaZoe = await PatientsDeTest.CreerAsync(api, "Aka", $"Zoé {t}");
        var eba = await PatientsDeTest.CreerAsync(api, "eba", $"Paul {t}");
        var akaAbel1 = await PatientsDeTest.CreerAsync(api, "AKA", $"abel {t}");
        var akaAbel2 = await PatientsDeTest.CreerAsync(api, "Aka", $"Abel {t}");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var attendu = new[] { akaAbel1, akaAbel2, akaZoe, eba, ebene, ezan }.Select(p => p.Id.ToString()).ToList();
            Assert.Equal(attendu, await IdsAsync(client, jeton, $"/patients?taille=50&q={t}"));

            using var page2 = await client.GetAsync($"/patients?q={t}&page=2&taille=4", jeton);
            var json = await ClientApi.LireJsonAsync(page2, HttpStatusCode.OK);
            Assert.Equal(["items", "total", "page", "taillePage", "totalDossiers", "nouveauxCeMois"], json.EnumerateObject().Select(p => p.Name));
            Assert.Equal(attendu[4..], json.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetString()));
            Assert.Equal(6, json.GetProperty("total").GetInt32());
            Assert.Equal(2, json.GetProperty("page").GetInt32());
            Assert.Equal(4, json.GetProperty("taillePage").GetInt32());
            Assert.True(json.GetProperty("totalDossiers").GetInt32() >= 6);

            var ligne = json.GetProperty("items")[0];
            Assert.Equal([.. ChampsPatient, "dernierRdv", "prochainRdv"], ligne.EnumerateObject().Select(p => p.Name));
            Assert.Equal(JsonValueKind.Null, ligne.GetProperty("dernierRdv").ValueKind);

            using var auDela = await client.GetAsync($"/patients?q={t}&page=3&taille=4", jeton);
            var vide = await ClientApi.LireJsonAsync(auDela, HttpStatusCode.OK);
            Assert.Empty(vide.GetProperty("items").EnumerateArray());
            Assert.Equal(6, vide.GetProperty("total").GetInt32());
        }
    }

    [Theory]
    [InlineData("page=0", "« page » doit être un entier à partir de 1.")]
    [InlineData("page=-1", "« page » doit être un entier à partir de 1.")]
    [InlineData("page=abc", "« page » doit être un entier à partir de 1.")]
    [InlineData("page=", "« page » doit être un entier à partir de 1.")]
    [InlineData("page=1000000", "« page » doit être un entier à partir de 1.")]
    [InlineData("taille=0", "« taille » doit être un entier de 1 à 50.")]
    [InlineData("taille=51", "« taille » doit être un entier de 1 à 50.")]
    [InlineData("taille=x", "« taille » doit être un entier de 1 à 50.")]
    public async Task Liste_400_page_et_taille(string parametre, string detail)
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var reponse = await client.GetAsync($"/patients?{parametre}", jeton);
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.BadRequest);
            Assert.Equal("Requête invalide", probleme.GetProperty("title").GetString());
            Assert.Equal(detail, probleme.GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Liste_q_de_100_caracteres_au_plus_apres_les_espaces_du_bord()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var trop = await client.GetAsync($"/patients?q={new string('a', 101)}", jeton);
            Assert.Equal("La recherche dépasse 100 caractères.",
                (await ClientApi.LireProblemeAsync(trop, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            using var juste = await client.GetAsync($"/patients?q={Q("  " + new string('a', 100) + "  ")}", jeton);
            Assert.Equal(0, (await ClientApi.LireJsonAsync(juste, HttpStatusCode.OK)).GetProperty("total").GetInt32());
        }
    }

    /* ------------------------------------------------------------------ */
    /* Fiche (§ 2) et droits du médecin (§ 6)                              */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Fiche_200_ETag_400_404()
    {
        var patient = await PatientsDeTest.CreerAsync(api, "Kouassi", "Aya", date: "1981-03-14");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            using var lue = await client.GetAsync($"/patients/{patient.Id}", jeton);
            var json = await ClientApi.LireJsonAsync(lue, HttpStatusCode.OK);
            Assert.Equal(ChampsPatient, json.EnumerateObject().Select(p => p.Name));
            Assert.Equal($"\"{json.GetProperty("version").GetString()}\"", ClientApi.Etag(lue));
            Assert.Equal(patient.NumeroDossier, json.GetProperty("numeroDossier").GetString());
            Assert.Equal("1981-03-14", json.GetProperty("dateNaissance").GetString());
            Assert.Equal(JsonValueKind.Null, json.GetProperty("adresse").ValueKind);

            using var invalide = await client.GetAsync("/patients/p.412", jeton);
            Assert.Equal("Identifiant de patient invalide.",
                (await ClientApi.LireProblemeAsync(invalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            using var inconnue = await client.GetAsync($"/patients/{Guid.NewGuid()}", jeton);
            var probleme = await ClientApi.LireProblemeAsync(inconnue, HttpStatusCode.NotFound);
            Assert.Equal("Patient introuvable", probleme.GetProperty("title").GetString());
            Assert.Equal("Ce patient n’existe pas.", probleme.GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Medecin_sans_fiche_403_partout()
    {
        var patient = await PatientsDeTest.CreerAsync(api, "Konan", "Awa");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin);
        using (client)
        {
            foreach (var chemin in new[] { "/patients", $"/patients/{patient.Id}", $"/patients/{patient.Id}/historique" })
            {
                using var reponse = await client.GetAsync(chemin, jeton);
                Assert.Equal("Vous ne voyez que vos propres patients et rendez-vous.",
                    (await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Forbidden)).GetProperty("detail").GetString());
            }
        }
    }

    [Fact]
    public async Task Medecin_ne_voit_que_les_patients_qui_ont_un_rdv_avec_lui_et_ses_seuls_reperes()
    {
        var moi = await MedecinsDeTest.CreerAsync(api);
        var confrere = await MedecinsDeTest.CreerAsync(api);
        var maintenant = api.Horloge.GetUtcNow();
        var moisDernier = new DateTimeOffset(maintenant.Year, maintenant.Month, 1, 0, 0, 0, TimeSpan.Zero).AddDays(-1);
        var t = PatientsDeTest.Temoin();
        var commun = await PatientsDeTest.CreerAsync(api, "Ouattara", $"Seydou {t}");
        var duConfrere = await PatientsDeTest.CreerAsync(api, "Diallo", $"Moussa {t}");
        var annule = await PatientsDeTest.CreerAsync(api, "Sylla", $"Mariétou {t}");
        var ancien = await PatientsDeTest.CreerAsync(api, "Kra", $"Lucien {t}", creeLe: moisDernier);
        var honore = api.RendezVous.Ajouter(commun.Id, moi, maintenant.AddDays(-3), StatutRdv.Honore);
        var prochainConfrere = api.RendezVous.Ajouter(commun.Id, confrere, maintenant.AddDays(2), StatutRdv.Planifie);
        api.RendezVous.Ajouter(duConfrere.Id, confrere, maintenant.AddDays(-1), StatutRdv.Honore);
        api.RendezVous.Ajouter(annule.Id, moi, maintenant.AddDays(5), StatutRdv.Annule);
        api.RendezVous.Ajouter(ancien.Id, moi, maintenant.AddDays(-40), StatutRdv.Absent);

        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: moi.Id);
        using (client)
        {
            using var liste = await client.GetAsync("/patients?taille=50", jeton);
            var page = await ClientApi.LireJsonAsync(liste, HttpStatusCode.OK);
            Assert.Equal([ancien.Id, commun.Id, annule.Id], page.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
            Assert.Equal(3, page.GetProperty("totalDossiers").GetInt32());
            Assert.Equal(2, page.GetProperty("nouveauxCeMois").GetInt32());
            var ligne = page.GetProperty("items")[1];
            Assert.Equal(honore.Id, ligne.GetProperty("dernierRdv").GetProperty("rendezVousId").GetGuid());
            Assert.Equal("Honore", ligne.GetProperty("dernierRdv").GetProperty("statut").GetString());
            Assert.Equal(JsonValueKind.Null, ligne.GetProperty("prochainRdv").ValueKind);   // le RDV du confrère ne compte pas

            using var sienne = await client.GetAsync($"/patients/{commun.Id}", jeton);
            await ClientApi.LireJsonAsync(sienne, HttpStatusCode.OK);
            using var autre = await client.GetAsync($"/patients/{duConfrere.Id}", jeton);
            await ClientApi.LireProblemeAsync(autre, HttpStatusCode.Forbidden);
            using var inconnue = await client.GetAsync($"/patients/{Guid.NewGuid()}", jeton);   // 404 avant 403
            await ClientApi.LireProblemeAsync(inconnue, HttpStatusCode.NotFound);

            using var historique = await client.GetAsync($"/patients/{commun.Id}/historique", jeton);
            var h = await ClientApi.LireJsonAsync(historique, HttpStatusCode.OK);
            Assert.Equal([honore.Id], h.GetProperty("rendezVous").EnumerateArray().Select(r => r.GetProperty("id").GetGuid()));
            using var historiqueAutre = await client.GetAsync($"/patients/{duConfrere.Id}/historique", jeton);
            await ClientApi.LireProblemeAsync(historiqueAutre, HttpStatusCode.Forbidden);
        }

        // La secrétaire voit les RDV de tous les médecins : le prochain RDV est celui du confrère.
        var (_, secretariat, jetonSecretariat) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (secretariat)
        {
            using var liste = await secretariat.GetAsync($"/patients?q={t}+ouattara", jetonSecretariat);
            var ligne = (await ClientApi.LireJsonAsync(liste, HttpStatusCode.OK)).GetProperty("items")[0];
            Assert.Equal(prochainConfrere.Id, ligne.GetProperty("prochainRdv").GetProperty("rendezVousId").GetGuid());
            Assert.Equal("Planifie", ligne.GetProperty("prochainRdv").GetProperty("statut").GetString());
        }
    }

    /* ------------------------------------------------------------------ */
    /* Historique (§ 7)                                                    */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Historique_trie_limite_avec_la_derniere_visite_honoree()
    {
        var medecin = await MedecinsDeTest.CreerAsync(api);
        var autre = await MedecinsDeTest.CreerAsync(api);
        var patient = await PatientsDeTest.CreerAsync(api, "Koffi", "Ange", date: "1992-05-19");
        var maintenant = api.Horloge.GetUtcNow();
        var visite = api.RendezVous.Ajouter(patient.Id, medecin, maintenant.AddDays(-10), StatutRdv.Honore);
        var absent = api.RendezVous.Ajouter(patient.Id, autre, maintenant.AddDays(-2), StatutRdv.Absent);
        var aVenir = api.RendezVous.Ajouter(patient.Id, autre, maintenant.AddDays(7), StatutRdv.Planifie);
        api.RendezVous.Ajouter(patient.Id, medecin, maintenant.AddDays(-100), StatutRdv.Honore);

        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var reponse = await client.GetAsync($"/patients/{patient.Id}/historique?taille=2", jeton);
            var h = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
            Assert.Equal(["patient", "derniereVisite", "rendezVous"], h.EnumerateObject().Select(p => p.Name));
            Assert.Equal(["id", "nom", "prenoms", "telephone", "sexe", "dateNaissance"], h.GetProperty("patient").EnumerateObject().Select(p => p.Name));
            Assert.Equal(visite.Id, h.GetProperty("derniereVisite").GetProperty("rendezVousId").GetGuid());
            Assert.Equal(medecin.Nom, h.GetProperty("derniereVisite").GetProperty("medecin").GetProperty("nom").GetString());
            var rdvs = h.GetProperty("rendezVous").EnumerateArray().ToList();
            Assert.Equal([aVenir.Id, absent.Id], rdvs.Select(r => r.GetProperty("id").GetGuid()));
            Assert.Equal(
                ["id", "patient", "medecin", "debut", "fin", "motif", "precisions", "statut", "motifAnnulation", "commentaireAnnulation",
                    "rappelSms", "creePar", "creeLe", "arriveLe", "version"],
                rdvs[0].EnumerateObject().Select(p => p.Name));
            Assert.Equal(patient.Id, rdvs[0].GetProperty("patient").GetProperty("id").GetGuid());

            using var parDefaut = await client.GetAsync($"/patients/{patient.Id}/historique", jeton);
            Assert.Equal(4, (await ClientApi.LireJsonAsync(parDefaut, HttpStatusCode.OK)).GetProperty("rendezVous").GetArrayLength());

            foreach (var taille in new[] { "0", "51", "x", "", "100" })
            {
                using var invalide = await client.GetAsync($"/patients/{patient.Id}/historique?taille={taille}", jeton);
                Assert.Equal("« taille » doit être un entier de 1 à 50.",
                    (await ClientApi.LireProblemeAsync(invalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            }
            using var mauvaisId = await client.GetAsync("/patients/abc/historique", jeton);
            await ClientApi.LireProblemeAsync(mauvaisId, HttpStatusCode.BadRequest);
            using var inconnu = await client.GetAsync($"/patients/{Guid.NewGuid()}/historique", jeton);
            await ClientApi.LireProblemeAsync(inconnu, HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task Sans_rdv_historique_vide_et_derniere_visite_nulle()
    {
        var patient = await PatientsDeTest.CreerAsync(api, "Soro", "Fatim");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            using var reponse = await client.GetAsync($"/patients/{patient.Id}/historique", jeton);
            var h = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
            Assert.Equal(JsonValueKind.Null, h.GetProperty("derniereVisite").ValueKind);
            Assert.Equal(0, h.GetProperty("rendezVous").GetArrayLength());
        }
    }

    /* ------------------------------------------------------------------ */
    /* Modification (§ 5)                                                  */
    /* ------------------------------------------------------------------ */

    [Fact]
    public async Task Modification_ordre_des_controles_version_et_journal()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            var telephone = PatientsDeTest.Telephone();
            var (id, v1, _) = await CreerParApiAsync(client, jeton, PatientsDeTest.Corps("Yao", $"Prisca {PatientsDeTest.Temoin()}", telephone, adresse: "Cocody Angré"));
            var chemin = $"/patients/{id}";
            var adresse = new { adresse = "Bingerville" };

            using (var r = await client.PatchAsync(chemin, adresse, jeton, null)) await ClientApi.LireProblemeAsync(r, HttpStatusCode.BadRequest);
            using (var r = await client.PatchAsync(chemin, adresse, jeton, $"W/\"{v1}\"")) await ClientApi.LireProblemeAsync(r, HttpStatusCode.BadRequest);
            using (var r = await client.PatchAsync("/patients/p.1", adresse, jeton, $"\"{v1}\"")) await ClientApi.LireProblemeAsync(r, HttpStatusCode.BadRequest);
            using (var r = await client.PatchAsync(chemin, new { }, jeton, $"\"{v1}\""))
            {
                Assert.Equal("Aucun champ à modifier : nom, prenoms, sexe, dateNaissance, telephone ou adresse.",
                    (await ClientApi.LireProblemeAsync(r, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            }
            using (var r = await client.PatchAsync(chemin, new { telephone = "0102030405 6" }, jeton, $"\"{v1}\""))
            {
                Assert.Equal(["telephone"], (await ClientApi.LireProblemeAsync(r, HttpStatusCode.BadRequest)).GetProperty("errors").EnumerateObject().Select(p => p.Name));
            }
            // 404 avant la version.
            using (var r = await client.PatchAsync($"/patients/{Guid.NewGuid()}", adresse, jeton, "\"perimee\""))
                await ClientApi.LireProblemeAsync(r, HttpStatusCode.NotFound);
            using (var r = await client.PatchAsync(chemin, adresse, jeton, "\"perimee\""))
            {
                var probleme = await ClientApi.LireProblemeAsync(r, HttpStatusCode.Conflict);
                Assert.Equal(TypeVersionPerimee, probleme.GetProperty("type").GetString());
                Assert.Equal("Ce dossier vient d’être modifié sur un autre poste.", probleme.GetProperty("detail").GetString());
            }

            using var modifie = await client.PatchAsync(chemin, new { adresse = "  Bingerville  " }, jeton, $"\"{v1}\"");
            var apres = await ClientApi.LireJsonAsync(modifie, HttpStatusCode.OK);
            Assert.Equal("Bingerville", apres.GetProperty("adresse").GetString());
            var v2 = apres.GetProperty("version").GetString()!;
            Assert.NotEqual(v1, v2);
            Assert.Equal($"\"{v2}\"", ClientApi.Etag(modifie));

            using (var r = await client.PatchAsync(chemin, new { adresse = "Cocody" }, jeton, $"\"{v1}\""))
                await ClientApi.LireProblemeAsync(r, HttpStatusCode.Conflict);

            // Aucun changement réel : 200, même version, rien de journalisé.
            using var inchange = await client.PatchAsync(chemin, new { adresse = "Bingerville", telephone = telephone[4..] }, jeton, $"\"{v2}\"");
            Assert.Equal(v2, (await ClientApi.LireJsonAsync(inchange, HttpStatusCode.OK)).GetProperty("version").GetString());
            Assert.Equal($"\"{v2}\"", ClientApi.Etag(inchange));

            var journal = await JournalAsync(id);
            Assert.Equal(2, journal.Count);
            var modification = journal[1];
            Assert.Equal(TypeAudit.Modification, modification.Type);
            Assert.Equal("Modification de patient", modification.Action);
            var c = Assert.Single(modification.Changements);
            Assert.Equal(("adresse", "Cocody Angré", "Bingerville"), (c.Champ, c.Avant, c.Apres));
            var local = telephone[4..];
            Assert.Equal($"+225 {local[..2]} {local[2..4]} {local[4..6]} {local[6..8]} {local[8..]}",
                modification.ChampsInchanges.Single(i => i.Libelle == "Téléphone").Valeur);
        }
    }

    [Fact]
    public async Task Modification_controle_les_doublons_seulement_si_identite_ou_telephone_change()
    {
        var t = PatientsDeTest.Temoin();
        var original = await PatientsDeTest.CreerAsync(api, "Kouassi", $"Aya {t}", date: "1981-03-14");
        var autreTelephone = PatientsDeTest.Telephone();
        var autre = await PatientsDeTest.CreerAsync(api, "Traoré", $"Ibrahim {t}", autreTelephone);
        var jumeau = await PatientsDeTest.CreerAsync(api, "KOUASSI", $"aya {t}", date: "1981-03-14");
        var nouveau = await PatientsDeTest.CreerAsync(api, "Yao", $"Ella {t}");
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            // L'adresse seule ne déclenche pas le contrôle, même pour un dossier qui a un jumeau.
            using var adresse = await client.PatchAsync($"/patients/{jumeau.Id}", new { adresse = "Yopougon" }, jeton, $"\"{jumeau.VersionTexte}\"");
            var vJumeau = (await ClientApi.LireJsonAsync(adresse, HttpStatusCode.OK)).GetProperty("version").GetString();

            // Version périmée avant doublon.
            using (var r = await client.PatchAsync($"/patients/{nouveau.Id}", new { telephone = autreTelephone }, jeton, "\"1\""))
                Assert.Equal(TypeVersionPerimee, (await ClientApi.LireProblemeAsync(r, HttpStatusCode.Conflict)).GetProperty("type").GetString());

            using (var r = await client.PatchAsync($"/patients/{nouveau.Id}", new { telephone = autreTelephone }, jeton, $"\"{nouveau.VersionTexte}\""))
            {
                var probleme = await ClientApi.LireProblemeAsync(r, HttpStatusCode.Conflict);
                Assert.Equal(TypeDoublon, probleme.GetProperty("type").GetString());
                var d = Assert.Single(probleme.GetProperty("doublons").EnumerateArray());
                Assert.Equal(autre.Id, d.GetProperty("id").GetGuid());
                Assert.Equal("""["telephone"]""", d.GetProperty("motifs").GetRawText());
            }

            // Le jumeau change de téléphone : lui-même est exclu, l'original est signalé.
            using (var r = await client.PatchAsync($"/patients/{jumeau.Id}", new { telephone = PatientsDeTest.Telephone() }, jeton, $"\"{vJumeau}\""))
            {
                var d = Assert.Single((await ClientApi.LireProblemeAsync(r, HttpStatusCode.Conflict)).GetProperty("doublons").EnumerateArray());
                Assert.Equal(original.Id, d.GetProperty("id").GetGuid());
            }

            using var confirme = await client.PatchAsync($"/patients/{nouveau.Id}",
                new { telephone = autreTelephone, doublonsConfirmes = new[] { autre.Id.ToString() } }, jeton, $"\"{nouveau.VersionTexte}\"");
            Assert.Equal(autreTelephone, (await ClientApi.LireJsonAsync(confirme, HttpStatusCode.OK)).GetProperty("telephone").GetString());
            var entree = Assert.Single(await JournalAsync(nouveau.Id));
            Assert.Equal("Modification de patient malgré un doublon possible", entree.Action);
            Assert.Equal($"{autre.NumeroDossier} (même téléphone)", entree.Changements.Single(c => c.Champ == "doublonsConfirmes").Apres);
        }
    }
}
