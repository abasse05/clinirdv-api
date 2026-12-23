using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Tests.Integration;

/// <summary>Gestion des comptes par l'Admin (regles-comptes.md) : création, rôle, désactivation, réinitialisation, protections.</summary>
public sealed class ComptesTests(FabriqueComptes api) : IClassFixture<FabriqueComptes>
{
    private static string EmailUnique() => $"c-{Guid.NewGuid():N}@tests.ci";

    private Task<List<EntreeAudit>> JournalAsync(Guid compteId) =>
        api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking()
            .Where(e => e.EntiteId == compteId.ToString() && e.Type == TypeAudit.Compte).OrderBy(e => e.Numero).ToListAsync());

    private Task<Utilisateur> RelireAsync(Guid id) =>
        api.AvecBaseAsync(db => db.Utilisateurs.AsNoTracking().SingleAsync(u => u.Id == id));

    private static string Version(Utilisateur u) => $"\"{u.Version}\"";

    [Fact]
    public async Task Liste_reservee_a_l_admin_triee_sans_aucun_secret()
    {
        var cible = await ComptesDeTest.CreerAsync(api, Role.Medecin);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (admin)
        {
            using var reponse = await admin.GetAsync("/comptes", jeton);
            var texte = await reponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
            Assert.DoesNotContain("empreinte", texte, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("generation", texte, StringComparison.OrdinalIgnoreCase);

            var comptes = JsonDocument.Parse(texte).RootElement.EnumerateArray().ToList();
            var compte = comptes.Single(c => c.GetProperty("id").GetGuid() == cible.Id);
            Assert.Equal(
                ["id", "nomComplet", "email", "role", "actif", "derniereConnexion", "desactiveLe", "medecinId", "doitChangerMotDePasse", "version"],
                compte.EnumerateObject().Select(p => p.Name));
            Assert.Equal("Medecin", compte.GetProperty("role").GetString());

            // Tri : actifs d'abord, puis Admin, Secrétaire, Médecin.
            var cles = comptes.Select(c => (Actif: c.GetProperty("actif").GetBoolean(), Role: Enum.Parse<Role>(c.GetProperty("role").GetString()!))).ToList();
            var ordre = cles.Select(c => (c.Actif ? 0 : 1) * 10 + (c.Role == Role.Admin ? 0 : c.Role == Role.Secretaire ? 1 : 2)).ToList();
            Assert.Equal(ordre.Order(), ordre);

            using var une = await admin.GetAsync($"/comptes/{cible.Id}", jeton);
            await ClientApi.LireJsonAsync(une, HttpStatusCode.OK);
            Assert.Equal(Version(cible), ClientApi.Etag(une));
            using var inconnu = await admin.GetAsync($"/comptes/{Guid.NewGuid()}", jeton);
            Assert.Equal("Ce compte n’existe pas.", (await ClientApi.LireProblemeAsync(inconnu, HttpStatusCode.NotFound)).GetProperty("detail").GetString());
        }

        var (_, secretaire, jetonSecretaire) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        using (secretaire)
        {
            using var refus = await secretaire.GetAsync("/comptes", jetonSecretaire);
            await ClientApi.LireProblemeAsync(refus, HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task Une_connexion_ne_change_pas_la_version_du_compte()
    {
        var cible = await ComptesDeTest.CreerAsync(api, Role.Secretaire);
        var versionAvant = Version(cible);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (admin)
        {
            // L'Admin ouvre le compte (formulaire de modification), puis le titulaire se connecte.
            using (var avant = await admin.GetAsync($"/comptes/{cible.Id}", jeton))
            {
                var compte = await ClientApi.LireJsonAsync(avant, HttpStatusCode.OK);
                Assert.Equal(versionAvant, ClientApi.Etag(avant));
                Assert.Equal(JsonValueKind.Null, compte.GetProperty("derniereConnexion").ValueKind);
            }

            api.Horloge.Advance(TimeSpan.FromMinutes(1));
            using (var titulaire = api.Client())
                await titulaire.ConnecterAsync(cible.Email, ComptesDeTest.MotDePasse);

            // La dernière connexion est bien enregistrée et relue, mais la version (xmin de la ligne utilisateurs) est identique.
            var relu = await RelireAsync(cible.Id);
            Assert.Equal(cible.Version, relu.Version);
            Assert.NotNull(relu.DerniereConnexion);
            Assert.Equal(api.Horloge.GetUtcNow(), relu.DerniereConnexion.Value, TimeSpan.FromMilliseconds(1));

            using (var apres = await admin.GetAsync($"/comptes/{cible.Id}", jeton))
            {
                var compte = await ClientApi.LireJsonAsync(apres, HttpStatusCode.OK);
                Assert.Equal(versionAvant, ClientApi.Etag(apres));
                Assert.Equal(JsonValueKind.String, compte.GetProperty("derniereConnexion").ValueKind);
            }

            // Le formulaire ouvert avant la connexion reste valable : pas de 409 version-perimee.
            using var modification = await admin.PatchAsync($"/comptes/{cible.Id}", new { actif = false }, jeton, versionAvant);
            await ClientApi.LireJsonAsync(modification, HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Creation_201_mot_de_passe_temporaire_une_seule_fois_jamais_journalise()
    {
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (admin)
        {
            var email = EmailUnique();
            using var reponse = await admin.PostAsync("/comptes", new { nomComplet = "  Tanoh   Fabienne ", email = email.ToUpperInvariant(), role = "Secretaire" }, jeton);
            var corps = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.Created);
            var compte = corps.GetProperty("compte");
            var id = compte.GetProperty("id").GetGuid();
            var temporaire = corps.GetProperty("motDePasseTemporaire").GetString()!;
            Assert.Matches(@"^[A-Z][a-z]+-\d{4}$", temporaire);
            Assert.Equal(email, compte.GetProperty("email").GetString());
            Assert.Equal("Tanoh Fabienne", compte.GetProperty("nomComplet").GetString());
            Assert.True(compte.GetProperty("doitChangerMotDePasse").GetBoolean());
            Assert.Equal($"/comptes/{id}", reponse.Headers.Location?.ToString());
            Assert.Equal($"\"{compte.GetProperty("version").GetString()}\"", ClientApi.Etag(reponse));

            var entree = Assert.Single(await JournalAsync(id));
            Assert.Equal("Compte créé · mot de passe temporaire", entree.Action);
            Assert.Equal(email, entree.EntiteLibelle);
            Assert.Equal(["Nom", "E-mail", "Rôle"], entree.Changements.Select(c => c.Libelle));
            Assert.Equal("Secrétaire", entree.Changements[2].Apres);
            Assert.DoesNotContain(temporaire, JsonSerializer.Serialize(entree), StringComparison.Ordinal);

            using var lu = await admin.GetAsync($"/comptes/{id}", jeton);
            Assert.DoesNotContain(temporaire, await lu.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

            using var client = api.Client();
            var session = await client.ConnecterAsync(email, temporaire);
            Assert.True(session.DoitChangerMotDePasse);
        }
    }

    [Fact]
    public async Task Creation_refusee_saisie_email_pris_fiche_prise_ou_inexistante()
    {
        var existant = await ComptesDeTest.CreerAsync(api);
        var fiche = await MedecinsDeTest.CreerAsync(api);
        await ComptesDeTest.CreerAsync(api, Role.Medecin, medecinId: fiche.Id);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (admin)
        {
            using var saisie = await admin.PostAsync("/comptes", new { nomComplet = "Yao Kouadio", email = EmailUnique(), role = "Medecin" }, jeton);
            var p400 = await ClientApi.LireProblemeAsync(saisie, HttpStatusCode.BadRequest);
            Assert.Equal("Vérifiez : fiche médecin.", p400.GetProperty("detail").GetString());
            Assert.Equal("Choisissez la fiche médecin à rattacher.", p400.GetProperty("errors").GetProperty("medecinId")[0].GetString());

            using var pris = await admin.PostAsync("/comptes", new { nomComplet = "Yao Kouadio", email = " " + existant.Email.ToUpperInvariant(), role = "Secretaire" }, jeton);
            var p409 = await ClientApi.LireProblemeAsync(pris, HttpStatusCode.Conflict);
            Assert.Equal("urn:clinirdv:probleme:email-pris", p409.GetProperty("type").GetString());
            Assert.Equal("Cette adresse e-mail est déjà utilisée par un autre compte.", p409.GetProperty("errors").GetProperty("email")[0].GetString());

            using var prise = await admin.PostAsync("/comptes", new { nomComplet = "Yao Kouadio", email = EmailUnique(), role = "Medecin", medecinId = fiche.Id }, jeton);
            var pFiche = await ClientApi.LireProblemeAsync(prise, HttpStatusCode.Conflict);
            Assert.Equal("urn:clinirdv:probleme:etat-incompatible", pFiche.GetProperty("type").GetString());
            Assert.Equal("Rattachement impossible", pFiche.GetProperty("title").GetString());
            Assert.Equal("Cette fiche médecin est déjà rattachée à un autre compte.", pFiche.GetProperty("errors").GetProperty("medecinId")[0].GetString());

            using var inexistante = await admin.PostAsync("/comptes", new { nomComplet = "Yao Kouadio", email = EmailUnique(), role = "Medecin", medecinId = "m-np" }, jeton);
            Assert.Equal("Cette fiche médecin n’existe pas.",
                (await ClientApi.LireProblemeAsync(inexistante, HttpStatusCode.Conflict)).GetProperty("detail").GetString());
        }
    }

    [Fact]
    public async Task Creation_d_un_medecin_rattache_sa_fiche()
    {
        var fiche = await MedecinsDeTest.CreerAsync(api);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (admin)
        {
            using var reponse = await admin.PostAsync("/comptes", new { nomComplet = $"Dr {fiche.Nom} Awa", email = EmailUnique(), role = "Medecin", medecinId = fiche.Id }, jeton);
            var compte = (await ClientApi.LireJsonAsync(reponse, HttpStatusCode.Created)).GetProperty("compte");
            Assert.Equal(fiche.Id, compte.GetProperty("medecinId").GetGuid());
            var entree = Assert.Single(await JournalAsync(compte.GetProperty("id").GetGuid()));
            Assert.Equal($"Dr {fiche.Nom} Awa", entree.Changements.Single(c => c.Champ == "medecinId").Apres);

            using var lue = await admin.GetAsync($"/medecins/{fiche.Id}", jeton);
            Assert.Equal(compte.GetProperty("id").GetGuid(), (await ClientApi.LireJsonAsync(lue, HttpStatusCode.OK)).GetProperty("utilisateurId").GetGuid());
        }
    }

    [Fact]
    public async Task Changement_de_role_revoque_les_sessions_et_detache_la_fiche()
    {
        var fiche = await MedecinsDeTest.CreerAsync(api);
        var (cible, clientCible, jetonCible) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin, medecinId: fiche.Id);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (clientCible)
        using (admin)
        {
            using var reponse = await admin.PatchAsync($"/comptes/{cible.Id}", new { role = "Secretaire", medecinId = (string?)null }, jeton, Version(cible));
            var compte = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
            Assert.Equal("Secretaire", compte.GetProperty("role").GetString());
            Assert.Equal(JsonValueKind.Null, compte.GetProperty("medecinId").ValueKind);
            Assert.NotEqual(Version(cible), ClientApi.Etag(reponse));

            using var revoque = await clientCible.CompteAsync(jetonCible);
            Assert.Equal(HttpStatusCode.Unauthorized, revoque.StatusCode);

            using var lue = await admin.GetAsync($"/medecins/{fiche.Id}", jeton);
            Assert.Equal(JsonValueKind.Null, (await ClientApi.LireJsonAsync(lue, HttpStatusCode.OK)).GetProperty("utilisateurId").ValueKind);

            var entree = Assert.Single(await JournalAsync(cible.Id));
            Assert.Equal("Rôle modifié", entree.Action);
            Assert.Equal([("Rôle", "Médecin", "Secrétaire"), ("Fiche médecin", $"Dr {fiche.Nom} Awa", null)],
                entree.Changements.Select(c => (c.Libelle, c.Avant, c.Apres)));
        }
    }

    [Fact]
    public async Task Rattacher_une_fiche_sans_changer_de_role_ne_revoque_pas()
    {
        var fiche = await MedecinsDeTest.CreerAsync(api);
        var (cible, clientCible, jetonCible) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (clientCible)
        using (admin)
        {
            using var sansFiche = await admin.PatchAsync($"/comptes/{cible.Id}", new { role = "Medecin" }, jeton, Version(cible));
            Assert.Equal("Choisissez la fiche médecin à rattacher.",
                (await ClientApi.LireProblemeAsync(sansFiche, HttpStatusCode.Conflict)).GetProperty("errors").GetProperty("medecinId")[0].GetString());

            using var reponse = await admin.PatchAsync($"/comptes/{cible.Id}", new { role = "Medecin", medecinId = fiche.Id }, jeton, Version(cible));
            Assert.Equal(fiche.Id, (await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK)).GetProperty("medecinId").GetGuid());
            Assert.Equal("Fiche médecin rattachée", Assert.Single(await JournalAsync(cible.Id)).Action);

            using var toujours = await clientCible.GetAsync("/medecins", jetonCible);
            Assert.Equal(fiche.Id, Assert.Single((await ClientApi.LireJsonAsync(toujours, HttpStatusCode.OK)).EnumerateArray()).GetProperty("id").GetGuid());
        }
    }

    [Fact]
    public async Task Desactivation_revoque_et_refuse_la_connexion_reactivation_la_rend()
    {
        var (cible, clientCible, jetonCible) = await ComptesDeTest.ConnecterAsync(api, Role.Secretaire);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (clientCible)
        using (admin)
        {
            using var desactive = await admin.PatchAsync($"/comptes/{cible.Id}", new { actif = false }, jeton, Version(cible));
            var compte = await ClientApi.LireJsonAsync(desactive, HttpStatusCode.OK);
            Assert.False(compte.GetProperty("actif").GetBoolean());
            Assert.Equal(api.Horloge.GetUtcNow().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
                compte.GetProperty("desactiveLe").GetString());
            var etag = ClientApi.Etag(desactive);

            using (var revoque = await clientCible.CompteAsync(jetonCible)) Assert.Equal(HttpStatusCode.Unauthorized, revoque.StatusCode);
            using (var connexion = await clientCible.ConnexionAsync(cible.Email, ComptesDeTest.MotDePasse)) Assert.Equal(HttpStatusCode.Unauthorized, connexion.StatusCode);

            // Même état : 200 sans changement ni journal.
            using (var identique = await admin.PatchAsync($"/comptes/{cible.Id}", new { actif = false }, jeton, etag))
                Assert.Equal(etag, ClientApi.Etag(identique));

            using var reactive = await admin.PatchAsync($"/comptes/{cible.Id}", new { actif = true }, jeton, etag);
            var apres = await ClientApi.LireJsonAsync(reactive, HttpStatusCode.OK);
            Assert.Equal(JsonValueKind.Null, apres.GetProperty("desactiveLe").ValueKind);
            await clientCible.ConnecterAsync(cible.Email, ComptesDeTest.MotDePasse);

            Assert.Equal(["Compte désactivé", "Compte réactivé"], (await JournalAsync(cible.Id)).Select(e => e.Action));
        }
    }

    [Fact]
    public async Task Protections_soi_meme_et_version_perimee_avant_protection()
    {
        var (moi, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (admin)
        {
            async Task<JsonElement> Refus(HttpResponseMessage r) => await ClientApi.LireProblemeAsync(r, HttpStatusCode.Conflict);

            using (var perimee = await admin.PatchAsync($"/comptes/{moi.Id}", new { actif = false }, jeton, "\"0\""))
                Assert.Equal("urn:clinirdv:probleme:version-perimee", (await Refus(perimee)).GetProperty("type").GetString());

            foreach (var (corps, raison, detail) in new (object, string, string)[]
            {
                (new { actif = false }, "soi-meme-desactivation", "Vous ne pouvez pas désactiver votre propre compte."),
                (new { role = "Secretaire" }, "soi-meme-role", "Vous ne pouvez pas retirer votre propre rôle Admin."),
            })
            {
                using var reponse = await admin.PatchAsync($"/comptes/{moi.Id}", corps, jeton, Version(moi));
                var probleme = await Refus(reponse);
                Assert.Equal("urn:clinirdv:probleme:compte-protege", probleme.GetProperty("type").GetString());
                Assert.Equal("Action impossible", probleme.GetProperty("title").GetString());
                Assert.Equal(raison, probleme.GetProperty("raison").GetString());
                Assert.Equal(detail, probleme.GetProperty("detail").GetString());
            }

            using var reinit = await admin.EnvoyerAsync(HttpMethod.Post, $"/comptes/{moi.Id}/reinitialisation", null, jeton, Version(moi));
            Assert.Equal("soi-meme-reinitialisation", (await Refus(reinit)).GetProperty("raison").GetString());
            Assert.Empty(await JournalAsync(moi.Id));
        }
    }

    [Fact]
    public async Task Modification_corps_et_en_tetes_invalides_400_inconnu_404()
    {
        var cible = await ComptesDeTest.CreerAsync(api);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (admin)
        {
            const string Attendu = "Corps attendu : { role, medecinId? } (rôle Secretaire, Medecin ou Admin) ou { actif } (booléen).";
            foreach (var corps in new object[] { new { }, new { role = "Admin", actif = true }, new { role = "admin" }, new { actif = "non" },
                         new { role = (string?)null }, new { role = "Medecin", medecinId = "pas valide !" } })
            {
                using var r = await admin.PatchAsync($"/comptes/{cible.Id}", corps, jeton, Version(cible));
                Assert.Equal(Attendu, (await ClientApi.LireProblemeAsync(r, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            }
            using (var sansVersion = await admin.PatchAsync($"/comptes/{cible.Id}", new { actif = false }, jeton, null))
                await ClientApi.LireProblemeAsync(sansVersion, HttpStatusCode.BadRequest);
            using (var idInvalide = await admin.PatchAsync("/comptes/u-ks", new { actif = false }, jeton, Version(cible)))
                Assert.Equal("Identifiant de compte invalide.", (await ClientApi.LireProblemeAsync(idInvalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
            using (var inconnu = await admin.PatchAsync($"/comptes/{Guid.NewGuid()}", new { actif = false }, jeton, "\"1\""))
                await ClientApi.LireProblemeAsync(inconnu, HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task Reinitialisation_nouveau_temporaire_sessions_revoquees_jamais_journalise()
    {
        var (cible, clientCible, jetonCible) = await ComptesDeTest.ConnecterAsync(api, Role.Medecin);
        var (_, admin, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using (clientCible)
        using (admin)
        {
            using (var sansVersion = await admin.EnvoyerAsync(HttpMethod.Post, $"/comptes/{cible.Id}/reinitialisation", null, jeton, null))
                await ClientApi.LireProblemeAsync(sansVersion, HttpStatusCode.BadRequest);

            using var reponse = await admin.EnvoyerAsync(HttpMethod.Post, $"/comptes/{cible.Id}/reinitialisation", null, jeton, Version(cible));
            var corps = await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
            var temporaire = corps.GetProperty("motDePasseTemporaire").GetString()!;
            Assert.True(corps.GetProperty("compte").GetProperty("doitChangerMotDePasse").GetBoolean());

            using (var revoque = await clientCible.CompteAsync(jetonCible)) Assert.Equal(HttpStatusCode.Unauthorized, revoque.StatusCode);
            using (var ancien = await clientCible.ConnexionAsync(cible.Email, ComptesDeTest.MotDePasse)) Assert.Equal(HttpStatusCode.Unauthorized, ancien.StatusCode);
            Assert.True((await clientCible.ConnecterAsync(cible.Email, temporaire)).DoitChangerMotDePasse);

            var relu = await RelireAsync(cible.Id);
            Assert.Equal(api.Horloge.GetUtcNow().AddHours(24), relu.TemporaireExpireLe!.Value, TimeSpan.FromMilliseconds(1)); // timestamptz : microsecondes
            var entree = Assert.Single(await JournalAsync(cible.Id));
            Assert.Equal("Mot de passe réinitialisé · sessions révoquées", entree.Action);
            Assert.DoesNotContain(temporaire, JsonSerializer.Serialize(entree), StringComparison.Ordinal);

            using var rejouee = await admin.EnvoyerAsync(HttpMethod.Post, $"/comptes/{cible.Id}/reinitialisation", null, jeton, Version(cible));
            await ClientApi.LireProblemeAsync(rejouee, HttpStatusCode.Conflict);
        }
    }
}

public sealed class FabriqueComptes(BaseDeDonneesTests bd) : FabriqueApi(bd);
