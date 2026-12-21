namespace CliniRdv.Api.Http;

/// <summary>
/// Middleware : en-têtes de sécurité sur toutes les réponses, erreurs comprises (docs/api/regles-securite-http.md § 2).
/// Posés juste avant l'envoi des en-têtes (<c>OnStarting</c>) : un gestionnaire d'erreur qui vide la réponse ne les perd pas.
/// L'en-tête <c>Server</c> est coupé dans Kestrel (Program.cs), et aucun en-tête CORS n'est jamais produit.
/// </summary>
public sealed class EnTetesSecurite(RequestDelegate suivant)
{
    public Task InvokeAsync(HttpContext contexte)
    {
        var reponse = contexte.Response;
        reponse.OnStarting(() =>
        {
            var entetes = reponse.Headers;
            entetes.XContentTypeOptions = "nosniff";
            entetes.CacheControl = "no-store";
            entetes.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            entetes["Referrer-Policy"] = "no-referrer";
            // Le corps est toujours de l'UTF-8 ; le rédacteur de ProblemDetails n'annonce pas le charset.
            if (string.Equals(reponse.ContentType, "application/problem+json", StringComparison.OrdinalIgnoreCase))
                reponse.ContentType = "application/problem+json; charset=utf-8";
            return Task.CompletedTask;
        });
        return suivant(contexte);
    }
}
