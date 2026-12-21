using CliniRdv.Domaine.Comptes;
using CliniRdv.Infrastructure.Auth;

namespace CliniRdv.Api.Auth;

// Formes JSON des réponses d'authentification (camelCase à la sérialisation). Jamais d'empreinte ni de mot de passe.

/// <summary>Ce que le BFF montre de l'utilisateur connecté (<c>SessionUtilisateur</c> du front).</summary>
public sealed record UtilisateurSession(Guid Id, string NomComplet, Role Role);

/// <summary>Réponse de la connexion, du rafraîchissement et du changement de mot de passe.</summary>
public sealed record ReponseSession(UtilisateurSession Utilisateur, Jetons Jetons, bool DoitChangerMotDePasse)
{
    public static ReponseSession Depuis(SessionOuverte session) => new(
        new UtilisateurSession(session.Utilisateur.Id, session.Utilisateur.NomComplet, session.Utilisateur.Role),
        session.Jetons,
        session.Utilisateur.DoitChangerMotDePasse);
}

/// <summary><c>MonCompte</c> du front : écran Compte.</summary>
public sealed record MonCompte(Guid Id, string NomComplet, string Email, Role Role);
