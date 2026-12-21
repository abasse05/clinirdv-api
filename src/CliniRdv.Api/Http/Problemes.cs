using Microsoft.AspNetCore.Mvc;

namespace CliniRdv.Api.Http;

/// <summary>Valeurs de <c>ProblemDetails.type</c> propres à CliniRdv (<c>TYPES_PROBLEME</c> de <c>lib/types.ts</c>) ; sinon <c>about:blank</c>.</summary>
public static class TypesProbleme
{
    public const string ParDefaut = "about:blank";
    public const string VersionPerimee = "urn:clinirdv:probleme:version-perimee";
    public const string EtatIncompatible = "urn:clinirdv:probleme:etat-incompatible";
    public const string DoublonPossible = "urn:clinirdv:probleme:doublon-possible";
    public const string CreneauPris = "urn:clinirdv:probleme:creneau-pris";
    public const string PatientIndisponible = "urn:clinirdv:probleme:patient-indisponible";
    public const string CreneauInvalide = "urn:clinirdv:probleme:creneau-invalide";
    public const string RdvAReprogrammer = "urn:clinirdv:probleme:rdv-a-reprogrammer";
    public const string CompteProtege = "urn:clinirdv:probleme:compte-protege";
    public const string EmailPris = "urn:clinirdv:probleme:email-pris";
    public const string MotDePasseAChanger = "urn:clinirdv:probleme:mot-de-passe-a-changer";
}

/// <summary>
/// Réponses d'erreur au format ProblemDetails (RFC 9457), avec les titres et les phrases du front
/// (<c>lib/server/http.ts</c>, routes <c>app/api/auth/*</c>). Le <c>detail</c> est une phrase française prête à
/// afficher, sans donnée personnelle.
/// </summary>
public static class Problemes
{
    public static ProblemDetails Creer(int status, string titre, string? detail = null, string type = TypesProbleme.ParDefaut) =>
        new() { Status = status, Title = titre, Detail = detail, Type = type };

    public static ProblemDetails SessionExpiree() =>
        Creer(StatusCodes.Status401Unauthorized, "Session expirée", "Votre session a expiré. Reconnectez-vous pour continuer.");

    public static ProblemDetails AccesRefuse() =>
        Creer(StatusCodes.Status403Forbidden, "Accès refusé", "Vous n’avez pas accès à cet élément.");

    public static ProblemDetails MotDePasseAChanger() =>
        Creer(StatusCodes.Status403Forbidden, "Mot de passe à changer", "Choisissez votre mot de passe avant de continuer.", TypesProbleme.MotDePasseAChanger);

    public static ProblemDetails ClientNonAutorise() =>
        Creer(StatusCodes.Status401Unauthorized, "Client non autorisé", "Ce client n’est pas autorisé à appeler l’API.");

    public static ProblemDetails TropDeTentatives(string detail) =>
        Creer(StatusCodes.Status429TooManyRequests, "Trop de tentatives", detail);

    /* Résultats d'endpoint (IResult) */

    public static IResult Resultat(ProblemDetails probleme) => TypedResults.Problem(probleme);

    public static IResult RequeteInvalide(string detail) =>
        Resultat(Creer(StatusCodes.Status400BadRequest, "Requête invalide", detail));

    /// <summary>401 unique et générique de la connexion (regles-auth.md § 2).</summary>
    public static IResult ConnexionImpossible() =>
        Resultat(Creer(StatusCodes.Status401Unauthorized, "Connexion impossible", "Adresse e-mail ou mot de passe incorrect."));

    /// <summary>429 avec l'en-tête <c>Retry-After</c> en secondes.</summary>
    public static IResult TropDeTentatives(HttpContext contexte, int secondes, string detail)
    {
        contexte.Response.Headers.RetryAfter = secondes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Resultat(TropDeTentatives(detail));
    }

    /// <summary>400 sur un champ (ValidationProblemDetails : <c>errors.{champ}</c>).</summary>
    public static IResult Champ(string titre, string champ, string message) =>
        TypedResults.Problem(new HttpValidationProblemDetails(new Dictionary<string, string[]> { [champ] = [message] })
        {
            Status = StatusCodes.Status400BadRequest,
            Title = titre,
            Detail = message,
            Type = TypesProbleme.ParDefaut,
        });

    /// <summary>Écrit un ProblemDetails hors endpoint (middleware, gestionnaire d'autorisation).</summary>
    public static async Task EcrireAsync(HttpContext contexte, ProblemDetails probleme)
    {
        contexte.Response.StatusCode = probleme.Status ?? StatusCodes.Status500InternalServerError;
        var service = contexte.RequestServices.GetRequiredService<IProblemDetailsService>();
        await service.WriteAsync(new ProblemDetailsContext { HttpContext = contexte, ProblemDetails = probleme });
    }
}
