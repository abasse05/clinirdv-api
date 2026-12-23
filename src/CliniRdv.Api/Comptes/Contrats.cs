using System.Globalization;
using CliniRdv.Domaine.Comptes;

namespace CliniRdv.Api.Comptes;

// Formes JSON des comptes (camelCase à la sérialisation), identiques aux types du front (lib/types.ts).
// Jamais d'empreinte, de sel, de génération de session ni d'expiration du temporaire.

/// <summary><c>Compte</c> du front : ce que voit l'Admin.</summary>
public sealed record CompteJson(
    Guid Id,
    string NomComplet,
    string Email,
    Role Role,
    bool Actif,
    DateTimeOffset? DerniereConnexion,
    DateTimeOffset? DesactiveLe,
    Guid? MedecinId,
    bool DoitChangerMotDePasse,
    string Version)
{
    public static CompteJson Depuis(Utilisateur u)
    {
        ArgumentNullException.ThrowIfNull(u);
        return new(u.Id, u.NomComplet, u.Email, u.Role, u.Actif, u.DerniereConnexion, u.DesactiveLe, u.MedecinId,
            u.DoitChangerMotDePasse, u.Version.ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary><c>CompteEtMotDePasse</c> : création et réinitialisation. Le mot de passe temporaire n'est renvoyé qu'ici, une fois.</summary>
public sealed record CompteEtMotDePasseJson(CompteJson Compte, string MotDePasseTemporaire);
