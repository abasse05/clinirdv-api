namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Durées de session (regles-auth.md § 7, tranché pour le lot 1) : jeton d'accès court, déconnexion après
/// 30 minutes d'inactivité, et au plus 8 heures après la connexion, quelle que soit l'activité.
/// </summary>
public static class ReglesSession
{
    public static readonly TimeSpan DureeJetonAcces = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan Inactivite = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan DureeMax = TimeSpan.FromHours(8);

    /// <summary>
    /// Marge pendant laquelle un jeton de rafraîchissement déjà utilisé est refusé sans révoquer la session :
    /// deux requêtes parallèles du BFF qui rafraîchissent en même temps ne déconnectent pas l'utilisateur.
    /// Au-delà, une réutilisation est traitée comme un vol : la session est révoquée.
    /// </summary>
    public static readonly TimeSpan MargeReutilisation = TimeSpan.FromSeconds(30);

    /// <summary>Fin de la session ouverte maintenant (plafond absolu).</summary>
    public static DateTimeOffset FinSession(DateTimeOffset ouverture) => ouverture + DureeMax;

    /// <summary>Fin de validité d'un jeton de rafraîchissement émis maintenant : inactivité, bornée par la fin de la session.</summary>
    public static DateTimeOffset FinRafraichissement(DateTimeOffset maintenant, DateTimeOffset finSession)
    {
        var parInactivite = maintenant + Inactivite;
        return parInactivite < finSession ? parInactivite : finSession;
    }

    /// <summary>Fin de validité d'un jeton d'accès émis maintenant, bornée elle aussi par la fin de la session.</summary>
    public static DateTimeOffset FinJetonAcces(DateTimeOffset maintenant, DateTimeOffset finSession)
    {
        var fin = maintenant + DureeJetonAcces;
        return fin < finSession ? fin : finSession;
    }
}
