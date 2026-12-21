using CliniRdv.Api.Http;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Auth;
using CliniRdv.Infrastructure.Securite;

namespace CliniRdv.Api.Auth;

/// <summary>
/// Routes d'authentification (docs/api/regles-auth.md). Minces : elles lisent et contrôlent la forme de la requête,
/// appellent <see cref="ServiceAuthentification"/>, puis traduisent son résultat en réponse HTTP.
/// </summary>
public static class EndpointsAuth
{
    private const string TitreMotDePasseRefuse = "Mot de passe refusé";

    public static IEndpointRouteBuilder MapperAuth(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth");
        auth.MapPost("/connexion", ConnexionAsync).AllowAnonymous().RequireRateLimiting(PolitiquesLimite.ConnexionParIp);
        auth.MapPost("/rafraichissement", RafraichissementAsync).AllowAnonymous();
        auth.MapPost("/deconnexion", DeconnexionAsync).AllowAnonymous();
        auth.MapGet("/compte", CompteAsync); // politique par défaut : connecté, mot de passe changé
        auth.MapPost("/mot-de-passe", MotDePasseAsync).RequireAuthorization(Politiques.MotDePasseAChangerPermis);
        return app;
    }

    /// <summary>POST /auth/connexion { email, motDePasse } → 200 ReponseSession · 400 · 401 générique · 429 + Retry-After.</summary>
    private static async Task<IResult> ConnexionAsync(HttpContext contexte, ServiceAuthentification service, CancellationToken ct)
    {
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        var email = CorpsJson.LireTexte(corps, "email").Valeur;
        var motDePasse = CorpsJson.LireTexte(corps, "motDePasse").Valeur;
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(motDePasse)
            || email.Length > Email.LongueurMax || motDePasse.Length > ReglesMotDePasse.LongueurMax)
            return Problemes.RequeteInvalide("Adresse e-mail et mot de passe sont obligatoires.");

        var resultat = await service.ConnecterAsync(email, motDePasse, IpClient.Lire(contexte), ct);
        return resultat switch
        {
            ResultatConnexion.Ouverte o => TypedResults.Ok(ReponseSession.Depuis(o.Session)),
            ResultatConnexion.Bloquee b => Problemes.TropDeTentatives(contexte, b.SecondesAttente, "Trop de tentatives de connexion. Réessayez plus tard."),
            _ => Problemes.ConnexionImpossible(),
        };
    }

    /// <summary>POST /auth/rafraichissement { jetonRafraichissement } → 200 ReponseSession (nouvelle paire) · 400 · 401.</summary>
    private static async Task<IResult> RafraichissementAsync(HttpContext contexte, ServiceAuthentification service, CancellationToken ct)
    {
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        var jeton = CorpsJson.LireTexte(corps, "jetonRafraichissement").Valeur;
        if (string.IsNullOrEmpty(jeton)) return Problemes.RequeteInvalide("Le jeton de rafraîchissement est obligatoire.");

        var session = await service.RafraichirAsync(jeton, ct);
        return session is null ? Problemes.Resultat(Problemes.SessionExpiree()) : TypedResults.Ok(ReponseSession.Depuis(session));
    }

    /// <summary>POST /auth/deconnexion { jetonRafraichissement } → 204, toujours (même jeton inconnu ou expiré).</summary>
    private static async Task<IResult> DeconnexionAsync(HttpContext contexte, ServiceAuthentification service, CancellationToken ct)
    {
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        await service.DeconnecterAsync(CorpsJson.LireTexte(corps, "jetonRafraichissement").Valeur, ct);
        return TypedResults.NoContent();
    }

    /// <summary>GET /auth/compte → 200 MonCompte, toujours celui du jeton · 401 · 403 si mot de passe à changer.</summary>
    private static async Task<IResult> CompteAsync(HttpContext contexte, ServiceAuthentification service, CancellationToken ct)
    {
        if (!EmetteurJetons.LireIdentite(contexte.User, out var utilisateurId, out _, out _))
            return Problemes.Resultat(Problemes.SessionExpiree());
        var compte = await service.LireCompteAsync(utilisateurId, ct);
        return compte is null
            ? Problemes.Resultat(Problemes.SessionExpiree())
            : TypedResults.Ok(new MonCompte(compte.Id, compte.NomComplet, compte.Email, compte.Role));
    }

    /// <summary>
    /// POST /auth/mot-de-passe { actuel?, nouveau } → 200 ReponseSession (jetons renouvelés de la session courante).
    /// Ordre (regles-auth.md § 5) : 401 → 400 actuel (forme) → 400 nouveau (règles) → 429 → 400 actuel (absent ou faux)
    /// → 400 nouveau (identique) → 200.
    /// </summary>
    private static async Task<IResult> MotDePasseAsync(HttpContext contexte, ServiceAuthentification service, CancellationToken ct)
    {
        if (!EmetteurJetons.LireIdentite(contexte.User, out var utilisateurId, out var sessionId, out _))
            return Problemes.Resultat(Problemes.SessionExpiree());
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;

        var actuel = CorpsJson.LireTexte(corps, "actuel");
        if (actuel.Present && (!actuel.EstChaine || actuel.Valeur!.Length > ReglesMotDePasse.LongueurMax))
            return Problemes.Champ(TitreMotDePasseRefuse, "actuel", ReglesMotDePasse.MessageActuelRequis);

        var nouveau = CorpsJson.LireTexte(corps, "nouveau").Valeur;
        if (ReglesMotDePasse.Erreur(nouveau) is { } regle)
            return Problemes.Champ(TitreMotDePasseRefuse, "nouveau", regle);

        var resultat = await service.ChangerMotDePasseAsync(utilisateurId, sessionId, actuel.Valeur, nouveau!, IpClient.Lire(contexte), ct);
        return resultat switch
        {
            ResultatChangementMotDePasse.Change c => TypedResults.Ok(ReponseSession.Depuis(c.Session)),
            ResultatChangementMotDePasse.Bloque b => Problemes.TropDeTentatives(contexte, b.SecondesAttente,
                "Trop de tentatives avec un mot de passe actuel incorrect. Réessayez plus tard."),
            ResultatChangementMotDePasse.ActuelRequis => Problemes.Champ(TitreMotDePasseRefuse, "actuel", ReglesMotDePasse.MessageActuelRequis),
            ResultatChangementMotDePasse.ActuelIncorrect => Problemes.Champ(TitreMotDePasseRefuse, "actuel", ReglesMotDePasse.MessageActuelIncorrect),
            ResultatChangementMotDePasse.Identique i => Problemes.Champ(TitreMotDePasseRefuse, "nouveau",
                ReglesMotDePasse.Erreur(nouveau, egalAuTemporaire: i.Temporaire, egalAActuel: !i.Temporaire)!),
            _ => Problemes.Resultat(Problemes.SessionExpiree()),
        };
    }
}
