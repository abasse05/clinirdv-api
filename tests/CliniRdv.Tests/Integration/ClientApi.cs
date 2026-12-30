using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CliniRdv.Tests.Integration;

public sealed record UtilisateurLu(Guid Id, string NomComplet, string Role);

public sealed record JetonsLus(string JetonAcces, DateTimeOffset JetonAccesExpireLe, string JetonRafraichissement, DateTimeOffset JetonRafraichissementExpireLe);

public sealed record SessionLue(UtilisateurLu Utilisateur, JetonsLus Jetons, bool DoitChangerMotDePasse);

/// <summary>Petit client typé pour les routes d'authentification, comme le BFF les appellera.</summary>
public sealed class ClientApi(HttpClient http) : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public HttpClient Http => http;

    public Task<HttpResponseMessage> PostAsync(string chemin, object? corps, string? jetonAcces = null) =>
        EnvoyerAsync(HttpMethod.Post, chemin, corps is null ? null : JsonContent.Create(corps, options: Json), jetonAcces);

    public Task<HttpResponseMessage> PostBrutAsync(string chemin, string corps) =>
        EnvoyerAsync(HttpMethod.Post, chemin, new StringContent(corps, Encoding.UTF8, "application/json"), null);

    public Task<HttpResponseMessage> GetAsync(string chemin, string? jetonAcces = null) =>
        EnvoyerAsync(HttpMethod.Get, chemin, null, jetonAcces);

    /// <summary>Requête avec corps JSON facultatif et en-tête <c>If-Match</c> envoyé tel quel (même mal formé).</summary>
    public Task<HttpResponseMessage> EnvoyerAsync(HttpMethod methode, string chemin, object? corps, string? jetonAcces, string? ifMatch) =>
        EnvoyerAsync(methode, chemin, corps is null ? null : JsonContent.Create(corps, options: Json), jetonAcces, ifMatch);

    /// <summary>POST avec corps JSON facultatif et <c>If-Match</c> (mutations des ressources versionnées).</summary>
    public Task<HttpResponseMessage> PostAsync(string chemin, object? corps, string jetonAcces, string? ifMatch) =>
        EnvoyerAsync(HttpMethod.Post, chemin, corps, jetonAcces, ifMatch);

    public Task<HttpResponseMessage> PatchAsync(string chemin, object? corps, string jetonAcces, string? ifMatch) =>
        EnvoyerAsync(HttpMethod.Patch, chemin, corps, jetonAcces, ifMatch);

    /// <summary>Corps JSON d'une réponse réussie (statut vérifié).</summary>
    public static async Task<JsonElement> LireJsonAsync(HttpResponseMessage reponse, HttpStatusCode attendu)
    {
        var texte = await reponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(reponse.StatusCode == attendu, $"Statut {(int)reponse.StatusCode} au lieu de {(int)attendu} : {texte}");
        return JsonDocument.Parse(texte).RootElement.Clone();
    }

    /// <summary>Valeur brute de l'en-tête ETag (« "123" »).</summary>
    public static string Etag(HttpResponseMessage reponse) => reponse.Headers.ETag?.Tag ?? throw new InvalidOperationException("ETag absent.");

    public Task<HttpResponseMessage> ConnexionAsync(string email, string motDePasse) =>
        PostAsync("/auth/connexion", new { email, motDePasse });

    /// <summary>Connexion qui doit réussir : renvoie la session lue.</summary>
    public async Task<SessionLue> ConnecterAsync(string email, string motDePasse)
    {
        using var reponse = await ConnexionAsync(email, motDePasse);
        return await LireAsync<SessionLue>(reponse, HttpStatusCode.OK);
    }

    public Task<HttpResponseMessage> RafraichirAsync(string jeton) =>
        PostAsync("/auth/rafraichissement", new { jetonRafraichissement = jeton });

    public Task<HttpResponseMessage> CompteAsync(string jetonAcces) => GetAsync("/auth/compte", jetonAcces);

    public Task<HttpResponseMessage> MotDePasseAsync(string jetonAcces, object corps) => PostAsync("/auth/mot-de-passe", corps, jetonAcces);

    public static async Task<T> LireAsync<T>(HttpResponseMessage reponse, HttpStatusCode attendu)
    {
        var texte = await reponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(reponse.StatusCode == attendu, $"Statut {(int)reponse.StatusCode} au lieu de {(int)attendu} : {texte}");
        return JsonSerializer.Deserialize<T>(texte, Json)!;
    }

    /// <summary>Corps d'erreur en ProblemDetails, avec vérification du statut et du type de contenu.</summary>
    public static async Task<JsonElement> LireProblemeAsync(HttpResponseMessage reponse, HttpStatusCode attendu)
    {
        var texte = await reponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(reponse.StatusCode == attendu, $"Statut {(int)reponse.StatusCode} au lieu de {(int)attendu} : {texte}");
        Assert.Equal("application/problem+json; charset=utf-8", reponse.Content.Headers.ContentType?.ToString());
        return JsonDocument.Parse(texte).RootElement.Clone();
    }

    private async Task<HttpResponseMessage> EnvoyerAsync(HttpMethod methode, string chemin, HttpContent? contenu, string? jetonAcces, string? ifMatch = null)
    {
        using var requete = new HttpRequestMessage(methode, chemin) { Content = contenu };
        if (jetonAcces is not null) requete.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jetonAcces);
        if (ifMatch is not null) requete.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        return await http.SendAsync(requete, TestContext.Current.CancellationToken);
    }

    public void Dispose() => http.Dispose();
}
