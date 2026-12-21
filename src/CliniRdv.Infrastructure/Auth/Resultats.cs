using CliniRdv.Domaine.Comptes;

namespace CliniRdv.Infrastructure.Auth;

// Résultats typés du service d'authentification. C# n'a pas d'union discriminée : une hiérarchie de records
// scellée en tient lieu, et l'appelant (l'endpoint) fait un `switch` exhaustif pour choisir la réponse HTTP.

/// <summary>Paire de jetons renvoyée au BFF (jamais en cookie, jamais dans un log).</summary>
public sealed record Jetons(
    string JetonAcces,
    DateTimeOffset JetonAccesExpireLe,
    string JetonRafraichissement,
    DateTimeOffset JetonRafraichissementExpireLe);

/// <summary>Session ouverte ou prolongée : le compte et ses nouveaux jetons.</summary>
public sealed record SessionOuverte(Utilisateur Utilisateur, Jetons Jetons);

public abstract record ResultatConnexion
{
    private ResultatConnexion() { }

    public sealed record Ouverte(SessionOuverte Session) : ResultatConnexion;

    /// <summary>Refus générique : compte inconnu, mauvais mot de passe, compte désactivé, temporaire expiré.</summary>
    public sealed record Refusee : ResultatConnexion;

    /// <summary>Couple (IP, e-mail) bloqué : secondes avant de réessayer (<c>Retry-After</c>).</summary>
    public sealed record Bloquee(int SecondesAttente) : ResultatConnexion;
}

public abstract record ResultatChangementMotDePasse
{
    private ResultatChangementMotDePasse() { }

    public sealed record Change(SessionOuverte Session) : ResultatChangementMotDePasse;

    /// <summary>Session révoquée, expirée, ou compte désactivé entre-temps.</summary>
    public sealed record SessionInvalide : ResultatChangementMotDePasse;

    public sealed record Bloque(int SecondesAttente) : ResultatChangementMotDePasse;

    public sealed record ActuelRequis : ResultatChangementMotDePasse;

    public sealed record ActuelIncorrect : ResultatChangementMotDePasse;

    /// <summary>Nouveau mot de passe identique à l'actuel ; <paramref name="Temporaire"/> : l'actuel est le temporaire.</summary>
    public sealed record Identique(bool Temporaire) : ResultatChangementMotDePasse;
}

/// <summary>Ce que chaque requête authentifiée relit en base : rôle à jour et mot de passe à changer.</summary>
public sealed record EtatSession(Role Role, bool DoitChangerMotDePasse);
