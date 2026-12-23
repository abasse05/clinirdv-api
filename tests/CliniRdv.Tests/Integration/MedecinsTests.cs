using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Tests.Integration;

/// <summary>Fiches médecins (regles-medecins.md) : droits par rôle, création, modification avec If-Match, RDV à reprogrammer.</summary>
public sealed class MedecinsTests(FabriqueMedecins api) : IClassFixture<FabriqueMedecins>
{
    private const string TypeVersionPerimee = "urn:clinirdv:probleme:version-perimee";

    private static async Task<JsonElement> ProblemeAsync(HttpResponseMessage reponse, HttpStatusCode statut) =>
        await ClientApi.LireProblemeAsync(reponse, statut);

    private Task<List<EntreeAudit>> JournalAsync(Guid medecinId) =>
        api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking().Where(e => e.EntiteId == medecinId.ToString()).OrderBy(e => e.Numero).ToListAsync());

    [Fact]
    public async Task Secretaire_lit_toutes_les_fiches_triees_avec_la_forme_du_front()
    {
        var b = await MedecinsDeTest.CreerAsync(api, nom: "Zzbeta" + MedecinsDeTest.NomUnique()[4..]);
        var a = await MedecinsDeTest.CreerAsync(api, actif: false, nom: "Ébène" + MedecinsDeTest.NomUnique()[4..]);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (client)
        {
            using var reponse = await client.GetAsync("/medecins", jeton);
            var liste = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
            var noms = liste.EnumerateArray().Select(m => m.GetProperty("nom").GetString()!).ToList();
            Assert.Equal(noms.Order(Domaine.Regles.Noms.Francais), noms);
            Assert.True(noms.IndexOf(a.Nom) < noms.IndexOf(b.Nom), "Ébène (accent) se range avant Zz… comme en français.");

            var fiche = liste.EnumerateArray().Single(m => m.GetProperty("id").GetGuid() == a.Id);
            Assert.Equal(
                ["id", "nom", "prenoms", "specialite", "actif", "motifInactivite", "dateRetour", "dureeCreneau", "horaires", "utilisateurId", "version"],
                fiche.EnumerateObject().Select(p => p.Name));
            Assert.False(fiche.GetProperty("actif").GetBoolean());
            Assert.Equal("En congé", fiche.GetProperty("motifInactivite").GetString());
            Assert.Equal("""[{"jour":1,"debut":"08:00","fin":"12:00"}]""", fiche.GetProperty("horaires").GetRawText());
            Assert.Equal(JsonValueKind.Null, fiche.GetProperty("utilisateurId").ValueKind);
            Assert.Equal(JsonValueKind.String, fiche.GetProperty("version").ValueKind);
        }
    }

    [Fact]
    public async Task Un_medecin_ne_voit_que_sa_propre_fiche()
    {
        var sienne = await MedecinsDeTest.CreerAsync(api);
        var confrere = await MedecinsDeTest.CreerAsync(api);
        var (compte, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: sienne.Id);
        using (client)
        {
            using var liste = await client.GetAsync("/medecins", jeton);
            var fiches = await ClientApi.LireJsonAsync(liste, HttpStatusCode.OK);
            var seule = Assert.Single(fiches.EnumerateArray());
            Assert.Equal(sienne.Id, seule.GetProperty("id").GetGuid());
            Assert.Equal(compte.Id, seule.GetProperty("utilisateurId").GetGuid());

            using var lue = await client.GetAsync($"/medecins/{sienne.Id}", jeton);
            await ClientApi.LireJsonAsync(lue, HttpStatusCode.OK);
            Assert.Equal($"\"{sienne.Version}\"", ClientApi.Etag(lue));

            using var autre = await client.GetAsync($"/medecins/{confrere.Id}", jeton);
            var probleme = await ProblemeAsync(autre, HttpStatusCode.Forbidden);
            Assert.Equal("Vous ne voyez que vos propres patients et rendez-vous.", probleme.GetProperty("detail").GetString());

            // Identifiant inconnu : 403 aussi (le périmètre passe avant l'existence, et ne révèle rien).
            using var inconnu = await client.GetAsync($"/medecins/{Guid.NewGuid()}", jeton);
            await ProblemeAsync(inconnu, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Medecin_sans_fiche_rattachee_403()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin);
        using (client)
        {
            using var reponse = await client.GetAsync("/medecins", jeton);
            await ProblemeAsync(reponse, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Sans_jeton_401_et_mot_de_passe_a_changer_403()
    {
        using var anonyme = api.Client();
        using var sansJeton = await anonyme.GetAsync("/medecins");
        await ProblemeAsync(sansJeton, HttpStatusCode.Unauthorized);

        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin, temporaire: true);
        using (client)
        {
            using var reponse = await client.PostAsync("/medecins", MedecinsDeTest.Corps(), jeton);
            var probleme = await ProblemeAsync(reponse, HttpStatusCode.Forbidden);
            Assert.Equal("urn:clinirdv:probleme:mot-de-passe-a-changer", probleme.GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task Fiche_identifiant_invalide_400_inconnu_404()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            using var invalide = await client.GetAsync("/medecins/m-np", jeton);
            Assert.Equal("Identifiant de médecin invalide.", (await ProblemeAsync(invalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            using var inconnu = await client.GetAsync($"/medecins/{Guid.NewGuid()}", jeton);
            var probleme = await ProblemeAsync(inconnu, HttpStatusCode.NotFound);
            Assert.Equal("Médecin introuvable", probleme.GetProperty("title").GetString());
            Assert.Equal("Cette fiche médecin n’existe pas.", probleme.GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Creation_par_l_admin_201_etag_location_et_journal()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            var corps = MedecinsDeTest.Corps();
            corps["nom"] = "Dr " + corps["nom"];
            using var reponse = await client.PostAsync("/medecins", corps, jeton);
            var fiche = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.Created);
            var id = fiche.GetProperty("id").GetGuid();
            Assert.Equal($"/medecins/{id}", reponse.Headers.Location?.ToString());
            Assert.Equal($"\"{fiche.GetProperty("version").GetString()}\"", ClientApi.Etag(reponse));
            Assert.DoesNotContain("Dr", fiche.GetProperty("nom").GetString(), StringComparison.Ordinal);

            var entree = Assert.Single(await JournalAsync(id));
            Assert.Equal(TypeAudit.Creation, entree.Type);
            Assert.Equal("Création de fiche médecin", entree.Action);
            Assert.Equal(TypeEntite.Medecin, entree.EntiteType);
            Assert.Equal($"Dr {fiche.GetProperty("nom").GetString()} Awa · Pédiatrie", entree.EntiteLibelle);
            Assert.Equal(["nom", "prenoms", "specialite", "dureeCreneau", "horaires", "actif"], entree.Changements.Select(c => c.Champ));
            Assert.Equal("Lun · 08h–12h", entree.Changements.Single(c => c.Champ == "horaires").Apres);
        }
    }

    [Fact]
    public async Task Creation_saisie_invalide_400_errors_par_champ()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            var corps = MedecinsDeTest.Corps();
            corps["nom"] = "Koné2";
            corps["dureeCreneau"] = 25;
            corps["horaires"] = new[] { new { jour = 1, debut = "08:00", fin = "12:00" }, new { jour = 1, debut = "12:00", fin = "17:00" } };
            using var reponse = await client.PostAsync("/medecins", corps, jeton);
            var probleme = await ProblemeAsync(reponse, HttpStatusCode.BadRequest);
            Assert.Equal("Saisie invalide", probleme.GetProperty("title").GetString());
            Assert.Equal("Vérifiez : nom, durée de créneau, horaires.", probleme.GetProperty("detail").GetString());
            var erreurs = probleme.GetProperty("errors");
            Assert.Equal(["nom", "dureeCreneau", "horaires"], erreurs.EnumerateObject().Select(p => p.Name));
            // Durée invalide : la règle « au moins un créneau » est sautée, la pause est contrôlée.
            Assert.Equal("Lundi : aucune pause entre les deux plages : réunissez-les en une seule.", erreurs.GetProperty("horaires")[0].GetString());

            using var pasObjet = await client.PostAsync("/medecins", new List<int> { 1 }, jeton);
            Assert.Equal("Le corps de la requête doit être un objet JSON.", (await ProblemeAsync(pasObjet, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
        }
    }

    [Theory]
    [InlineData(Role.Secretaire)]
    [InlineData(Role.Medecin)]
    public async Task Creation_et_modification_reservees_a_l_admin(Role role)
    {
        var fiche = await MedecinsDeTest.CreerAsync(api);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, role, medecinId: role == Role.Medecin ? fiche.Id : null);
        using (client)
        {
            using var creation = await client.PostAsync("/medecins", MedecinsDeTest.Corps(), jeton);
            await ProblemeAsync(creation, HttpStatusCode.Forbidden);
            // 403 avant 400 : même sans If-Match ni corps valide.
            using var modification = await client.PatchAsync($"/medecins/{fiche.Id}", new { }, jeton, null);
            Assert.Equal("Vous n’avez pas accès à cet élément.", (await ProblemeAsync(modification, HttpStatusCode.Forbidden)).GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Modification_ordre_des_controles()
    {
        var fiche = await MedecinsDeTest.CreerAsync(api);
        var corps = MedecinsDeTest.Corps(fiche.Nom);
        var version = $"\"{fiche.Version}\"";
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            async Task<JsonElement> Patch(string chemin, object corpsPatch, string? ifMatch, HttpStatusCode statut)
            {
                using var r = await client.PatchAsync(chemin, corpsPatch, jeton, ifMatch);
                return await ProblemeAsync(r, statut);
            }

            await Patch("/medecins/pas-un-guid", corps, version, HttpStatusCode.BadRequest);
            foreach (var mauvais in new[] { "", "12", "W/\"12\"", "*", "\"1\", \"2\"" })
            {
                var p = await Patch($"/medecins/{fiche.Id}", corps, mauvais, HttpStatusCode.BadRequest);
                Assert.Equal("En-tête If-Match obligatoire : la version de l’élément, entre guillemets (ETag fort).", p.GetProperty("detail").GetString());
            }
            var avecConfirmes = new Dictionary<string, object?>(corps) { ["rdvConfirmes"] = "r-1" };
            Assert.Equal("« rdvConfirmes » doit être une liste d’identifiants de rendez-vous.",
                (await Patch($"/medecins/{fiche.Id}", avecConfirmes, version, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            avecConfirmes["rdvConfirmes"] = Enumerable.Range(0, 501).Select(i => $"r-{i}").ToArray();
            await Patch($"/medecins/{fiche.Id}", avecConfirmes, version, HttpStatusCode.BadRequest);

            // 400 (saisie) avant 404, 404 avant 409.
            var invalide = new Dictionary<string, object?>(corps) { ["specialite"] = "" };
            await Patch($"/medecins/{Guid.NewGuid()}", invalide, version, HttpStatusCode.BadRequest);
            await Patch($"/medecins/{Guid.NewGuid()}", corps, "\"0\"", HttpStatusCode.NotFound);

            var perimee = await Patch($"/medecins/{fiche.Id}", corps, "\"0\"", HttpStatusCode.Conflict);
            Assert.Equal(TypeVersionPerimee, perimee.GetProperty("type").GetString());
            Assert.Equal("Cette fiche vient d’être modifiée sur un autre poste.", perimee.GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Modification_inchangee_200_sans_journal_puis_modifiee_nouvel_etag_et_journal()
    {
        var fiche = await MedecinsDeTest.CreerAsync(api);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (client)
        {
            var corps = MedecinsDeTest.Corps(fiche.Nom);
            using (var inchangee = await client.PatchAsync($"/medecins/{fiche.Id}", corps, jeton, $"\"{fiche.Version}\""))
            {
                await ClientApi.LireJsonAsync(inchangee, HttpStatusCode.OK);
                Assert.Equal($"\"{fiche.Version}\"", ClientApi.Etag(inchangee));
            }
            Assert.Empty(await JournalAsync(fiche.Id));

            corps["actif"] = false;
            corps["motifInactivite"] = "En formation";
            corps["dateRetour"] = DateOnly.FromDateTime(api.Horloge.GetUtcNow().UtcDateTime.AddDays(10)).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            corps["rdvConfirmes"] = Array.Empty<string>();
            using var modifiee = await client.PatchAsync($"/medecins/{fiche.Id}", corps, jeton, $"\"{fiche.Version}\"");
            var apres = await ClientApi.LireJsonAsync(modifiee, HttpStatusCode.OK);
            Assert.False(apres.GetProperty("actif").GetBoolean());
            Assert.Equal(corps["dateRetour"], apres.GetProperty("dateRetour").GetString());
            var nouvelle = apres.GetProperty("version").GetString();
            Assert.NotEqual(fiche.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), nouvelle);
            Assert.Equal($"\"{nouvelle}\"", ClientApi.Etag(modifiee));

            var entree = Assert.Single(await JournalAsync(fiche.Id));
            Assert.Equal(TypeAudit.Modification, entree.Type);
            Assert.Equal("Modification de fiche médecin", entree.Action);
            Assert.Equal(["actif", "motifInactivite", "dateRetour"], entree.Changements.Select(c => c.Champ));
            Assert.Equal(["Nom", "Prénoms", "Spécialité", "Durée de créneau", "Horaires"], entree.ChampsInchanges.Select(c => c.Libelle));

            // L'ancienne version est désormais périmée.
            using var rejouee = await client.PatchAsync($"/medecins/{fiche.Id}", corps, jeton, $"\"{fiche.Version}\"");
            await ProblemeAsync(rejouee, HttpStatusCode.Conflict);
        }
    }

    [Fact]
    public async Task Rdv_a_reprogrammer_vide_jusqu_au_lot_rendez_vous_droits_et_erreurs()
    {
        var fiche = await MedecinsDeTest.CreerAsync(api, actif: false);
        var (_, secretaire, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (secretaire)
        {
            using var liste = await secretaire.GetAsync($"/medecins/{fiche.Id}/a-reprogrammer", jeton);
            Assert.Equal("[]", (await ClientApi.LireJsonAsync(liste, HttpStatusCode.OK)).GetRawText());
            using var inconnu = await secretaire.GetAsync($"/medecins/{Guid.NewGuid()}/a-reprogrammer", jeton);
            await ProblemeAsync(inconnu, HttpStatusCode.NotFound);
            using var invalide = await secretaire.GetAsync("/medecins/x/a-reprogrammer", jeton);
            await ProblemeAsync(invalide, HttpStatusCode.BadRequest);
        }
        var (_, medecin, jetonMedecin) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: fiche.Id);
        using (medecin)
        {
            using var refus = await medecin.GetAsync($"/medecins/{fiche.Id}/a-reprogrammer", jetonMedecin);
            await ProblemeAsync(refus, HttpStatusCode.Forbidden);
        }
    }
}

public sealed class FabriqueMedecins(BaseDeDonneesTests bd) : FabriqueApi(bd);
