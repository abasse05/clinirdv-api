using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// GET /audit et GET /audit/{id}. Base commune : chaque test lit les entrées d'un auteur qui lui est propre, ou d'une année
/// qu'il est seul à utiliser.
/// </summary>
public sealed class AuditTests(FabriqueApi api) : IClassFixture<FabriqueApi>
{
    private static EntreeAudit Entree(Guid? auteur, string date, TypeAudit type = TypeAudit.Creation, string action = "Création de RDV") => new()
    {
        UtilisateurId = auteur,
        UtilisateurNom = auteur is null ? "inconnu@tests.ci" : "Yapi Adjoua",
        UtilisateurRole = auteur is null ? null : Role.Secretaire,
        Date = DateTimeOffset.Parse(date, System.Globalization.CultureInfo.InvariantCulture),
        Type = type,
        Action = action,
        EntiteType = TypeEntite.RendezVous,
        EntiteLibelle = "Kouassi Aya · lun. 7 déc. 09h30",
        AdresseIp = "10.0.0.24",
    };

    private Task InscrireAsync(params EntreeAudit[] entrees) => api.AvecBaseAsync(async db =>
    {
        // Une écriture par entrée : les numéros suivent l'ordre du tableau.
        foreach (var e in entrees)
        {
            db.JournalAudit.Add(e);
            await db.SaveChangesAsync();
        }
    });

    private static async Task<JsonElement> LireAsync(ClientApi client, string jeton, string chemin)
    {
        using var reponse = await client.GetAsync(chemin, jeton);
        return await ClientApi.LireJsonAsync(reponse, HttpStatusCode.OK);
    }

    private static List<Guid> Ids(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("id").GetGuid())];

    [Fact]
    public async Task Admin_seul_403_avant_400()
    {
        foreach (var chemin in new[] { "/audit?page=0", "/audit/pas-un-guid" })
        {
            using var anonyme = api.Client();
            using var sansJeton = await anonyme.GetAsync(chemin);
            await ClientApi.LireProblemeAsync(sansJeton, HttpStatusCode.Unauthorized);
            foreach (var role in new[] { Role.Secretaire, Role.Medecin })
            {
                var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, role);
                using (client)
                using (var reponse = await client.GetAsync(chemin, jeton))
                    await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Forbidden);
            }
        }
    }

    [Fact]
    public async Task Lecture_seule_405_meme_pour_l_admin()
    {
        var entree = Entree(Guid.NewGuid(), "2042-01-06T09:00:00Z");
        await InscrireAsync(entree);
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        foreach (var methode in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Patch, HttpMethod.Delete })
            foreach (var chemin in new[] { "/audit", $"/audit/{entree.Id}" })
            {
                using var reponse = await client.EnvoyerAsync(methode, chemin, new { }, jeton, null);
                await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.MethodNotAllowed);
            }
        await LireAsync(client, jeton, $"/audit/{entree.Id}");
    }

    [Fact]
    public async Task Parametres_invalides_400_page_et_taille_d_abord()
    {
        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        const string pageOuTaille = "« page » doit être un entier positif et « taille » un entier de 1 à 50.";
        foreach (var (requete, detail) in new[]
        {
            ("taille=0", pageOuTaille), ("taille=51", pageOuTaille), ("page=0&type=x", pageOuTaille), ("page=-1", pageOuTaille), ("page=", pageOuTaille),
            ("page=10000", pageOuTaille), ("page=%D9%A1", pageOuTaille),
            ("utilisateur=u-ya", "« utilisateur » doit être un identifiant de compte."),
            ("du=2026-12-01", "« du » et « au » vont ensemble."),
            ("du=2026-01-01&au=2027-01-02", "La période couvre au plus 366 jours."),
        })
        {
            using var reponse = await client.GetAsync("/audit?" + requete, jeton);
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.BadRequest);
            Assert.Equal(("Requête invalide", detail), (probleme.GetProperty("title").GetString(), probleme.GetProperty("detail").GetString()));
        }
    }

    [Fact]
    public async Task Tri_date_puis_numero_pages_sans_recouvrement_et_page_vide_au_dela()
    {
        var auteur = Guid.NewGuid();
        // Quatre entrées au même instant : seul le numéro les départage.
        const string memeInstant = "2042-02-03T09:00:00Z";
        EntreeAudit[] entrees = [Entree(auteur, memeInstant), Entree(auteur, memeInstant), Entree(auteur, memeInstant), Entree(auteur, memeInstant),
            Entree(auteur, "2042-02-01T09:00:00Z"), Entree(auteur, "2042-02-04T09:00:00Z")];
        await InscrireAsync(entrees);
        List<Guid> attendu = [entrees[5].Id, entrees[3].Id, entrees[2].Id, entrees[1].Id, entrees[0].Id, entrees[4].Id];

        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        var parDefaut = await LireAsync(client, jeton, $"/audit?utilisateur={auteur}");
        Assert.Equal((6, 1, 20), (parDefaut.GetProperty("total").GetInt32(), parDefaut.GetProperty("page").GetInt32(), parDefaut.GetProperty("taillePage").GetInt32()));
        Assert.Equal(attendu, Ids(parDefaut));

        var lus = new List<Guid>();
        for (var page = 1; page <= 3; page++) lus.AddRange(Ids(await LireAsync(client, jeton, $"/audit?utilisateur={auteur}&taille=2&page={page}")));
        Assert.Equal(attendu, lus);
        var auDela = await LireAsync(client, jeton, $"/audit?utilisateur={auteur}&taille=2&page=4");
        Assert.Equal((0, 6), (auDela.GetProperty("items").GetArrayLength(), auDela.GetProperty("total").GetInt32()));
    }

    [Fact]
    public async Task Filtres_cumules_bornes_du_jour_et_auteur_inconnu()
    {
        var auteur = Guid.NewGuid();
        var premier = Entree(auteur, "2043-03-02T00:00:00Z");
        var dernier = Entree(auteur, "2043-03-03T23:59:59Z", TypeAudit.Compte, "Compte créé");
        var inconnu = Entree(null, "2043-03-03T10:00:00Z", TypeAudit.ConnexionRefusee, "Connexion refusée");
        await InscrireAsync(Entree(auteur, "2043-03-01T23:59:59Z"), premier, inconnu, dernier, Entree(auteur, "2043-03-04T00:00:00Z"));

        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        const string plage = "/audit?du=2043-03-02&au=2043-03-03";
        Assert.Equal([dernier.Id, inconnu.Id, premier.Id], Ids(await LireAsync(client, jeton, plage)));
        Assert.Equal([dernier.Id, premier.Id], Ids(await LireAsync(client, jeton, $"{plage}&utilisateur={auteur}")));
        Assert.Equal([dernier.Id], Ids(await LireAsync(client, jeton, $"{plage}&utilisateur={auteur}&type=Compte")));
        Assert.Empty(Ids(await LireAsync(client, jeton, $"{plage}&utilisateur={auteur}&type=ConnexionRefusee")));

        var refus = Assert.Single((await LireAsync(client, jeton, plage + "&type=ConnexionRefusee")).GetProperty("items").EnumerateArray());
        Assert.Equal("""{"id":null,"nomComplet":"inconnu@tests.ci","role":null}""", refus.GetProperty("utilisateur").GetRawText());
    }

    [Fact]
    public async Task Detail_forme_complete_changements_absents_s_il_n_y_en_a_pas_et_404()
    {
        var modification = Entree(Guid.NewGuid(), "2042-05-06T09:00:00Z", TypeAudit.Modification, "Modification de patient");
        modification.EntiteId = "0193f7a0-0001-7000-8000-000000000412";
        modification.Changements.Add(new ChangementChamp { Champ = "adresse", Libelle = "Adresse", Avant = null, Apres = "Cocody" });
        modification.ChampsInchanges.Add(new ChampInchange { Libelle = "Nom", Valeur = "Kouassi" });
        var simple = Entree(Guid.NewGuid(), "2042-05-06T09:01:00Z");
        await InscrireAsync(modification, simple);

        var (_, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        var detail = await LireAsync(client, jeton, $"/audit/{modification.Id}");
        Assert.Equal(["id", "reference", "date", "utilisateur", "type", "action", "entite", "poste", "adresseIp", "changements", "champsInchanges"],
            detail.EnumerateObject().Select(p => p.Name));
        Assert.Equal($"AUD-20420506-{modification.Numero:D4}", detail.GetProperty("reference").GetString());
        Assert.Equal("2042-05-06T09:00:00Z", detail.GetProperty("date").GetString());
        Assert.Equal("""[{"champ":"adresse","libelle":"Adresse","avant":null,"apres":"Cocody"}]""", detail.GetProperty("changements").GetRawText());
        Assert.Equal("""[{"libelle":"Nom","valeur":"Kouassi"}]""", detail.GetProperty("champsInchanges").GetRawText());

        var sans = await LireAsync(client, jeton, $"/audit/{simple.Id}");
        Assert.False(sans.TryGetProperty("changements", out _) || sans.TryGetProperty("champsInchanges", out _));

        using var absente = await client.GetAsync($"/audit/{Guid.NewGuid()}", jeton);
        var probleme = await ClientApi.LireProblemeAsync(absente, HttpStatusCode.NotFound);
        Assert.Equal(("Entrée introuvable", "Cette entrée du journal n’existe pas."), (probleme.GetProperty("title").GetString(), probleme.GetProperty("detail").GetString()));
        using var invalide = await client.GetAsync("/audit/a.418", jeton);
        Assert.Equal("Identifiant d’entrée invalide.", (await ClientApi.LireProblemeAsync(invalide, HttpStatusCode.BadRequest)).GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Une_vraie_action_se_relit_sans_secret_et_la_lecture_n_est_pas_journalisee()
    {
        var (compte, client, jeton) = await ComptesDeTest.ConnecterAsync(api, Role.Admin);
        using var _c = client;
        SessionLue session;
        using (var change = await client.MotDePasseAsync(jeton, new { actuel = ComptesDeTest.MotDePasse, nouveau = "Fromager2027" }))
            session = await ClientApi.LireAsync<SessionLue>(change, HttpStatusCode.OK);

        var chemin = $"/audit?utilisateur={compte.Id}";
        var page = await LireAsync(client, session.Jetons.JetonAcces, chemin);
        Assert.Equal(["Mot de passe changé par l’utilisateur", "Connexion"], page.GetProperty("items").EnumerateArray().Select(e => e.GetProperty("action").GetString()));
        foreach (var secret in new[] { ComptesDeTest.MotDePasse, "Fromager2027", session.Jetons.JetonAcces, session.Jetons.JetonRafraichissement })
            Assert.DoesNotContain(secret, page.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(2, (await LireAsync(client, session.Jetons.JetonAcces, chemin)).GetProperty("total").GetInt32());
    }
}
