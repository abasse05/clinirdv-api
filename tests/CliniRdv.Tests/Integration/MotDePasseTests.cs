using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Tests.Integration;

/// <summary>Mot de passe temporaire et changement de mot de passe (regles-auth.md § 4, 5, 8).</summary>
public sealed class MotDePasseTests(FabriqueMotDePasse api) : IClassFixture<FabriqueMotDePasse>
{
    private const string Nouveau = "Cocody-Palmiers2027";

    private static async Task<string> ErreurChampAsync(HttpResponseMessage reponse, string champ)
    {
        var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.BadRequest);
        Assert.Equal("Mot de passe refusé", probleme.GetProperty("title").GetString());
        var erreurs = probleme.GetProperty("errors");
        Assert.Equal([champ], erreurs.EnumerateObject().Select(p => p.Name));
        return erreurs.GetProperty(champ)[0].GetString()!;
    }

    [Fact]
    public async Task Premiere_connexion_toute_route_403_jusqu_au_changement()
    {
        var compte = await ComptesDeTest.CreerAsync(api, Role.Medecin, temporaire: true);
        using var client = api.Client();
        var session = await client.ConnecterAsync(compte.Email, ComptesDeTest.Temporaire);
        Assert.True(session.DoitChangerMotDePasse);

        using var bloque = await client.CompteAsync(session.Jetons.JetonAcces);
        var probleme = await ClientApi.LireProblemeAsync(bloque, HttpStatusCode.Forbidden);
        Assert.Equal("urn:clinirdv:probleme:mot-de-passe-a-changer", probleme.GetProperty("type").GetString());
        Assert.Equal("Mot de passe à changer", probleme.GetProperty("title").GetString());

        // Identique au temporaire : seul le serveur peut le vérifier.
        using var identique = await client.MotDePasseAsync(session.Jetons.JetonAcces, new { nouveau = ComptesDeTest.Temporaire + "X1" });
        Assert.Equal(HttpStatusCode.OK, identique.StatusCode); // (différent) : le changement réussit
        var apres = await ClientApi.LireAsync<SessionLue>(identique, HttpStatusCode.OK);
        Assert.False(apres.DoitChangerMotDePasse);

        using var compteLu = await client.CompteAsync(apres.Jetons.JetonAcces);
        Assert.Equal(HttpStatusCode.OK, compteLu.StatusCode);
        // L'ancien jeton d'accès (génération précédente) ne vaut plus rien.
        using var ancien = await client.CompteAsync(session.Jetons.JetonAcces);
        Assert.Equal(HttpStatusCode.Unauthorized, ancien.StatusCode);
    }

    [Fact]
    public async Task Premiere_connexion_nouveau_identique_au_temporaire_refuse_et_actuel_ignore()
    {
        var compte = await ComptesDeTest.CreerAsync(api, temporaire: true);
        // Un temporaire qui respecte les règles de forme, pour atteindre le contrôle « identique ».
        await api.AvecBaseAsync(async db =>
        {
            var hacheur = new CliniRdv.Infrastructure.Securite.HacheurMotDePasse();
            await db.Utilisateurs.Where(u => u.Id == compte.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.EmpreinteMotDePasse, hacheur.Hacher("Baobab-48270")));
        });
        using var client = api.Client();
        var session = await client.ConnecterAsync(compte.Email, "Baobab-48270");

        using var identique = await client.MotDePasseAsync(session.Jetons.JetonAcces, new { nouveau = "Baobab-48270" });
        Assert.Equal("Choisissez un mot de passe différent du mot de passe temporaire.", await ErreurChampAsync(identique, "nouveau"));

        using var ok = await client.MotDePasseAsync(session.Jetons.JetonAcces, new { actuel = "nimporte-quoi", nouveau = Nouveau });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Changement_volontaire_actuel_obligatoire_et_verifie()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var client = api.Client();
        var jeton = (await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse)).Jetons.JetonAcces;

        using var absent = await client.MotDePasseAsync(jeton, new { nouveau = Nouveau });
        Assert.Equal("Saisissez votre mot de passe actuel.", await ErreurChampAsync(absent, "actuel"));

        using var faux = await client.MotDePasseAsync(jeton, new { actuel = "Faux-mot-de-passe1", nouveau = Nouveau });
        Assert.Equal("Mot de passe actuel incorrect.", await ErreurChampAsync(faux, "actuel"));

        // « Actuel incorrect » passe avant « identique ».
        using var fauxEtIdentique = await client.MotDePasseAsync(jeton, new { actuel = "Faux-mot-de-passe1", nouveau = ComptesDeTest.MotDePasse });
        Assert.Equal("Mot de passe actuel incorrect.", await ErreurChampAsync(fauxEtIdentique, "actuel"));

        using var identique = await client.MotDePasseAsync(jeton, new { actuel = ComptesDeTest.MotDePasse, nouveau = ComptesDeTest.MotDePasse });
        Assert.Equal("Choisissez un mot de passe différent de l’actuel.", await ErreurChampAsync(identique, "nouveau"));
    }

    [Fact]
    public async Task Ordre_des_controles_forme_de_actuel_puis_regles_du_nouveau_puis_actuel()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var client = api.Client();
        var jeton = (await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse)).Jetons.JetonAcces;

        // actuel mal typé : refusé avant même les règles du nouveau.
        using var actuelNombre = await client.MotDePasseAsync(jeton, new { actuel = 42, nouveau = "court" });
        Assert.Equal("Saisissez votre mot de passe actuel.", await ErreurChampAsync(actuelNombre, "actuel"));

        // Règles du nouveau avant la vérification de l'actuel (faux ici).
        using var court = await client.MotDePasseAsync(jeton, new { actuel = "Faux-mot-de-passe1", nouveau = "Court1" });
        Assert.Equal("Le mot de passe doit contenir au moins 10 caractères.", await ErreurChampAsync(court, "nouveau"));
        using var sansMajuscule = await client.MotDePasseAsync(jeton, new { actuel = ComptesDeTest.MotDePasse, nouveau = "sansmajuscule1" });
        Assert.Equal("Le mot de passe doit contenir au moins une majuscule.", await ErreurChampAsync(sansMajuscule, "nouveau"));
        using var sansNouveau = await client.MotDePasseAsync(jeton, new { actuel = ComptesDeTest.MotDePasse });
        Assert.Equal("Choisissez un mot de passe.", await ErreurChampAsync(sansNouveau, "nouveau"));
    }

    [Fact]
    public async Task Cinq_mots_de_passe_actuels_faux_bloquent_429()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var client = api.Client();
        var jeton = (await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse)).Jetons.JetonAcces;
        for (var i = 0; i < 5; i++)
        {
            using var faux = await client.MotDePasseAsync(jeton, new { actuel = "Faux-mot-de-passe1", nouveau = Nouveau });
            Assert.Equal(HttpStatusCode.BadRequest, faux.StatusCode);
        }
        using var bloque = await client.MotDePasseAsync(jeton, new { actuel = ComptesDeTest.MotDePasse, nouveau = Nouveau });
        var probleme = await ClientApi.LireProblemeAsync(bloque, (HttpStatusCode)429);
        Assert.Equal("Trop de tentatives avec un mot de passe actuel incorrect. Réessayez plus tard.", probleme.GetProperty("detail").GetString());
        Assert.Equal(TimeSpan.FromMinutes(15), bloque.Headers.RetryAfter?.Delta);
        // Le compteur est partagé avec la connexion (même couple IP + e-mail).
        using var connexion = await client.ConnexionAsync(compte.Email, ComptesDeTest.MotDePasse);
        Assert.Equal((HttpStatusCode)429, connexion.StatusCode);
    }

    [Fact]
    public async Task Changement_reussi_revoque_les_autres_sessions_et_garde_la_courante()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var posteA = api.Client();
        using var posteB = api.Client();
        var a = await posteA.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
        var b = await posteB.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);

        using var change = await posteA.MotDePasseAsync(a.Jetons.JetonAcces, new { actuel = ComptesDeTest.MotDePasse, nouveau = Nouveau });
        var nouvelleA = await ClientApi.LireAsync<SessionLue>(change, HttpStatusCode.OK);

        // Poste B : révoqué (accès et rafraîchissement).
        using (var r = await posteB.CompteAsync(b.Jetons.JetonAcces)) Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        using (var r = await posteB.RafraichirAsync(b.Jetons.JetonRafraichissement)) Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        // Poste A : continue avec ses nouveaux jetons ; son ancien jeton de rafraîchissement est retiré.
        using (var r = await posteA.CompteAsync(nouvelleA.Jetons.JetonAcces)) Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using (var r = await posteA.RafraichirAsync(a.Jetons.JetonRafraichissement)) Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        using (var r = await posteA.RafraichirAsync(nouvelleA.Jetons.JetonRafraichissement)) Assert.Equal(HttpStatusCode.OK, r.StatusCode);

        // Nouveau mot de passe actif, ancien refusé.
        using (var r = await posteB.ConnexionAsync(compte.Email, ComptesDeTest.MotDePasse)) Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        await posteB.ConnecterAsync(compte.Email, Nouveau);

        var journal = await api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking()
            .Where(e => e.UtilisateurId == compte.Id && e.Type == TypeAudit.Compte).ToListAsync());
        var entree = Assert.Single(journal);
        Assert.Equal("Mot de passe changé par l’utilisateur", entree.Action);
        Assert.Equal(TypeEntite.Utilisateur, entree.EntiteType);
        Assert.Equal(compte.Email, entree.EntiteLibelle);
        var json = JsonSerializer.Serialize(journal);
        Assert.DoesNotContain(Nouveau, json, StringComparison.Ordinal);
        Assert.DoesNotContain(ComptesDeTest.MotDePasse, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sans_jeton_401()
    {
        using var client = api.Client();
        using var reponse = await client.PostAsync("/auth/mot-de-passe", new { nouveau = Nouveau });
        Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
    }
}

public sealed class FabriqueMotDePasse(BaseDeDonneesTests bd) : FabriqueApi(bd);
