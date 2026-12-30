using CliniRdv.Domaine.Regles;
using Microsoft.AspNetCore.Http.HttpResults;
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

    /// <summary>
    /// 400 « Saisie invalide » avec un message par champ (<c>errors.{champ}</c>, dans l'ordre des contrôles) et un
    /// <c>detail</c> qui les énumère (« Vérifiez : nom, prénoms. »), comme <c>saisieMedecinInvalide</c> du BFF.
    /// </summary>
    public static IResult SaisieInvalide(IEnumerable<ErreurChamp> erreurs, Func<string, string> libelleChamp)
    {
        var liste = erreurs.ToList();
        var errors = liste.ToDictionary(e => e.Champ, e => new[] { e.Message });
        return TypedResults.Problem(new HttpValidationProblemDetails(errors)
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Saisie invalide",
            Detail = $"Vérifiez : {string.Join(", ", liste.Select(e => libelleChamp(e.Champ)))}.",
            Type = TypesProbleme.ParDefaut,
        });
    }

    /// <summary>409 sur un champ : le <c>detail</c> et <c>errors.{champ}</c> portent le même message.</summary>
    private static ProblemHttpResult ConflitSurChamp(string titre, string type, string champ, string message) =>
        TypedResults.Problem(new HttpValidationProblemDetails(new Dictionary<string, string[]> { [champ] = [message] })
        {
            Status = StatusCodes.Status409Conflict,
            Title = titre,
            Detail = message,
            Type = type,
        });

    public static IResult Introuvable(string titre, string detail) =>
        Resultat(Creer(StatusCodes.Status404NotFound, titre, detail));

    /// <summary>403 du périmètre d'un médecin (fiche d'un confrère, compte sans fiche), phrase de <c>accesRefuse</c> du BFF.</summary>
    public static IResult HorsPerimetre() =>
        Resultat(Creer(StatusCodes.Status403Forbidden, "Accès refusé", "Vous ne voyez que vos propres patients et rendez-vous."));

    /// <summary>409 <c>version-perimee</c> : la version de <c>If-Match</c> ne correspond plus (modifié sur un autre poste).</summary>
    public static IResult VersionPerimee(string detail) =>
        Resultat(Creer(StatusCodes.Status409Conflict, "Version périmée", detail, TypesProbleme.VersionPerimee));

    /// <summary>409 <c>compte-protege</c> avec sa <c>raison</c> stable et la phrase prête à afficher.</summary>
    public static IResult CompteProtege(RaisonProtection raison)
    {
        ArgumentNullException.ThrowIfNull(raison);
        var probleme = Creer(StatusCodes.Status409Conflict, "Action impossible", raison.Message, TypesProbleme.CompteProtege);
        probleme.Extensions["raison"] = raison.Code;
        return Resultat(probleme);
    }

    /// <summary>409 <c>email-pris</c> (sans tenir compte de la casse), avec l'erreur sur le champ.</summary>
    public static IResult EmailPris() =>
        ConflitSurChamp("Adresse déjà utilisée", TypesProbleme.EmailPris, "email", "Cette adresse e-mail est déjà utilisée par un autre compte.");

    /// <summary>409 <c>etat-incompatible</c> : fiche médecin inexistante ou déjà rattachée, erreur sur <c>medecinId</c>.</summary>
    public static IResult RattachementImpossible(string message) =>
        ConflitSurChamp("Rattachement impossible", TypesProbleme.EtatIncompatible, "medecinId", message);

    /// <summary>409 <c>rdv-a-reprogrammer</c> : la liste dans l'extension <c>rendezVous</c> ; rien n'a été enregistré.</summary>
    public static IResult RdvAReprogrammer(string detail, object rendezVous)
    {
        var probleme = Creer(StatusCodes.Status409Conflict, "Rendez-vous à reprogrammer", detail, TypesProbleme.RdvAReprogrammer);
        probleme.Extensions["rendezVous"] = rendezVous;
        return Resultat(probleme);
    }

    /// <summary>
    /// 409 <c>doublon-possible</c> : des patients existants ressemblent à la saisie (extension <c>doublons</c>, sans
    /// adresse) ; rien n'a été enregistré. Le <c>detail</c> ne donne que leur nombre (<c>doublonPossible</c> du BFF).
    /// </summary>
    public static IResult DoublonPossible(int nombre, object doublons)
    {
        var detail = nombre > 1
            ? $"{nombre.ToString(System.Globalization.CultureInfo.InvariantCulture)} patients existants ressemblent à ce dossier. Vérifiez avant d’enregistrer."
            : "Un patient existant ressemble à ce dossier. Vérifiez avant d’enregistrer.";
        var probleme = Creer(StatusCodes.Status409Conflict, "Doublon possible", detail, TypesProbleme.DoublonPossible);
        probleme.Extensions["doublons"] = doublons;
        return Resultat(probleme);
    }

    /// <summary>
    /// 400 « Requête invalide » avec un message par champ (<c>errors.{champ}</c>) et un <c>detail</c> qui les met bout à
    /// bout, comme <c>demandeInvalide</c> du BFF (prise et reprogrammation de RDV).
    /// </summary>
    public static IResult DemandeInvalide(IReadOnlyList<ErreurChamp> erreurs)
    {
        ArgumentNullException.ThrowIfNull(erreurs);
        return TypedResults.Problem(new HttpValidationProblemDetails(erreurs.ToDictionary(e => e.Champ, e => new[] { e.Message }))
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Requête invalide",
            Detail = string.Join(" ", erreurs.Select(e => e.Message)),
            Type = TypesProbleme.ParDefaut,
        });
    }

    /// <summary>409 <c>etat-incompatible</c> avec sa <c>raison</c> stable et la phrase prête à afficher (<c>refus</c> du BFF).</summary>
    public static IResult Refus(RaisonRefus raison)
    {
        ArgumentNullException.ThrowIfNull(raison);
        var probleme = Creer(StatusCodes.Status409Conflict, "Action impossible", raison.Message, TypesProbleme.EtatIncompatible);
        probleme.Extensions["raison"] = raison.Code;
        return Resultat(probleme);
    }

    /// <summary>422 <c>creneau-invalide</c> : le créneau ne peut pas être réservé (règle dans <c>raison</c>).</summary>
    public static IResult CreneauInvalide(RaisonRefus raison)
    {
        ArgumentNullException.ThrowIfNull(raison);
        var probleme = Creer(StatusCodes.Status422UnprocessableEntity, "Créneau impossible", raison.Message, TypesProbleme.CreneauInvalide);
        probleme.Extensions["raison"] = raison.Code;
        return Resultat(probleme);
    }

    /// <summary>409 <c>creneau-pris</c> avec les prochains créneaux libres du même médecin (extension <c>creneauxProposes</c>).</summary>
    public static IResult CreneauPris(object creneauxProposes)
    {
        var probleme = Creer(StatusCodes.Status409Conflict, "Créneau déjà pris", "Ce créneau vient d’être pris par un autre rendez-vous.",
            TypesProbleme.CreneauPris);
        probleme.Extensions["creneauxProposes"] = creneauxProposes;
        return Resultat(probleme);
    }

    /// <summary>409 <c>patient-indisponible</c> : le patient a déjà un RDV qui chevauche ce créneau (sans donnée patient ni médecin).</summary>
    public static IResult PatientIndisponible() =>
        Resultat(Creer(StatusCodes.Status409Conflict, "Patient déjà attendu", "Ce patient a déjà un rendez-vous qui chevauche ce créneau.",
            TypesProbleme.PatientIndisponible));

    /// <summary>Écrit un ProblemDetails hors endpoint (middleware, gestionnaire d'autorisation).</summary>
    public static async Task EcrireAsync(HttpContext contexte, ProblemDetails probleme)
    {
        contexte.Response.StatusCode = probleme.Status ?? StatusCodes.Status500InternalServerError;
        var service = contexte.RequestServices.GetRequiredService<IProblemDetailsService>();
        await service.WriteAsync(new ProblemDetailsContext { HttpContext = contexte, ProblemDetails = probleme });
    }
}
