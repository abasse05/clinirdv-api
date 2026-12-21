using System.Net;
using System.Text.Json;

namespace CliniRdv.Tests.Integration;

/// <summary>Conventions communes : clé du BFF, santé, en-têtes de sécurité, ProblemDetails partout, pas de CORS.</summary>
public sealed class SocleHttpTests(FabriqueSocle api) : IClassFixture<FabriqueSocle>
{
    private readonly FabriqueApi _api = api;

    [Fact]
    public async Task Sante_repond_sans_cle_ni_jeton()
    {
        using var http = _api.CreateClient();
        using var reponse = await http.GetAsync(new Uri("/sante", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        Assert.Equal("{\"statut\":\"ok\"}", await reponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var bdOk = await http.GetAsync(new Uri("/sante/bd", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, bdOk.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("mauvaise-cle-0123456789abcdef0123456789abc")]
    public async Task Sans_la_bonne_cle_du_bff_tout_est_refuse_avant_le_routage(string? cle)
    {
        using var http = _api.CreateClient();
        if (cle is not null) http.DefaultRequestHeaders.Add("X-Cle-Bff", cle);
        // Route existante et route inexistante : même réponse, aucune route n'est révélée.
        foreach (var chemin in new[] { "/auth/compte", "/n-existe-pas" })
        {
            using var reponse = await http.GetAsync(new Uri(chemin, UriKind.Relative), TestContext.Current.CancellationToken);
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Unauthorized);
            Assert.Equal("Client non autorisé", probleme.GetProperty("title").GetString());
            Assert.Equal("about:blank", probleme.GetProperty("type").GetString());
        }
    }

    [Fact]
    public async Task Une_cle_en_double_est_refusee()
    {
        using var http = _api.CreateClient();
        http.DefaultRequestHeaders.Add("X-Cle-Bff", [FabriqueApi.CleBff, FabriqueApi.CleBff]);
        using var reponse = await http.GetAsync(new Uri("/auth/compte", UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
    }

    [Theory]
    [InlineData("/sante")]           // 200
    [InlineData("/auth/compte")]     // 401 (jeton absent)
    public async Task En_tetes_de_securite_sur_toutes_les_reponses(string chemin)
    {
        using var client = _api.Client();
        using var reponse = await client.GetAsync(chemin);
        Assert.Equal("nosniff", reponse.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-store", reponse.Headers.CacheControl?.ToString());
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", reponse.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("no-referrer", reponse.Headers.GetValues("Referrer-Policy").Single());
        Assert.False(reponse.Headers.Contains("Server"));
        Assert.False(reponse.Headers.Contains("X-Powered-By"));
        Assert.False(reponse.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task Aucun_en_tete_cors_meme_sur_une_requete_de_pre_vol()
    {
        using var client = _api.Client();
        using var requete = new HttpRequestMessage(HttpMethod.Options, "/auth/connexion");
        requete.Headers.Add("Origin", "https://site-malveillant.example");
        requete.Headers.Add("Access-Control-Request-Method", "POST");
        using var reponse = await client.Http.SendAsync(requete, TestContext.Current.CancellationToken);
        Assert.DoesNotContain(reponse.Headers, h => h.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(HttpStatusCode.NoContent, reponse.StatusCode);
    }

    [Fact]
    public async Task Une_route_inconnue_donne_un_404_en_problem_details_francais()
    {
        var compte = await ComptesDeTest.CreerAsync(_api);
        using var client = _api.Client();
        var session = await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
        using var reponse = await client.GetAsync("/n-existe-pas", session.Jetons.JetonAcces);
        var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.NotFound);
        Assert.Equal("about:blank", probleme.GetProperty("type").GetString());
        Assert.Equal("Introuvable", probleme.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Une_methode_non_permise_donne_un_405_en_problem_details()
    {
        var compte = await ComptesDeTest.CreerAsync(_api);
        using var client = _api.Client();
        var session = await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
        using var requete = new HttpRequestMessage(HttpMethod.Delete, "/auth/compte");
        requete.Headers.Authorization = new("Bearer", session.Jetons.JetonAcces);
        using var reponse = await client.Http.SendAsync(requete, TestContext.Current.CancellationToken);
        var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.MethodNotAllowed);
        Assert.Equal("Méthode non autorisée", probleme.GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("{pas du json")]
    [InlineData("[1,2]")]
    public async Task Un_corps_qui_n_est_pas_un_objet_json_donne_un_400(string corps)
    {
        using var client = _api.Client();
        using var reponse = await client.PostBrutAsync("/auth/connexion", corps);
        var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.BadRequest);
        Assert.Equal("Requête invalide", probleme.GetProperty("title").GetString());
        Assert.Equal("Le corps de la requête doit être un objet JSON.", probleme.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Json_en_camel_case_et_role_en_chaine()
    {
        var compte = await ComptesDeTest.CreerAsync(_api, CliniRdv.Domaine.Comptes.Role.Medecin);
        using var client = _api.Client();
        using var reponse = await client.ConnexionAsync(compte.Email, ComptesDeTest.MotDePasse);
        Assert.Equal("application/json; charset=utf-8", reponse.Content.Headers.ContentType?.ToString());
        var json = JsonDocument.Parse(await reponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)).RootElement;
        Assert.Equal("Medecin", json.GetProperty("utilisateur").GetProperty("role").GetString());
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}Z$", json.GetProperty("jetons").GetProperty("jetonAccesExpireLe").GetString());
    }
}

/// <summary>Fabrique propre à la classe (fixture de classe xUnit).</summary>
public sealed class FabriqueSocle(BaseDeDonneesTests bd) : FabriqueApi(bd);
