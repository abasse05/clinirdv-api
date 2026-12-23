using CliniRdv.Domaine.Regles;

namespace CliniRdv.Domaine.Comptes;

/// <summary>
/// Compte utilisateur. Jamais supprimé : seulement désactivé (docs/api/regles-comptes.md).
/// L'empreinte du mot de passe ne sort jamais de l'API (ni réponse, ni log, ni journal).
/// </summary>
public sealed class Utilisateur
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string NomComplet { get; set; }

    /// <summary>E-mail normalisé (<see cref="Email.Normaliser"/>) : unique sans tenir compte de la casse.</summary>
    public required string Email { get; set; }

    public Role Role { get; set; }

    public bool Actif { get; set; } = true;

    public DateTimeOffset? DesactiveLe { get; set; }

    /// <summary>Suivi des connexions, dans sa propre table : toujours présent (créé avec le compte).</summary>
    public ConnexionCompte Connexion { get; set; } = new();

    /// <summary>
    /// Raccourci vers <see cref="ConnexionCompte.DerniereLe"/>. Non mappé : la valeur vit dans <c>connexions_comptes</c>,
    /// si bien qu'une connexion ne change pas la version du compte.
    /// </summary>
    public DateTimeOffset? DerniereConnexion
    {
        get => Connexion.DerniereLe;
        set => Connexion.DerniereLe = value;
    }

    /// <summary>
    /// Fiche médecin rattachée (rôle Médecin uniquement) : un compte a au plus une fiche, une fiche au plus un compte
    /// (index unique). La liaison est portée par le compte : rattacher une fiche modifie le compte, pas la fiche.
    /// </summary>
    public Guid? MedecinId { get; set; }

    /// <summary>Empreinte PBKDF2 (PasswordHasher d'ASP.NET Core Identity), jamais le mot de passe.</summary>
    public required string EmpreinteMotDePasse { get; set; }

    /// <summary>Mot de passe temporaire à changer : toute route répond 403 sauf le changement et la déconnexion.</summary>
    public bool DoitChangerMotDePasse { get; set; }

    /// <summary>Fin de validité du mot de passe temporaire (24 h), <c>null</c> pour un mot de passe choisi.</summary>
    public DateTimeOffset? TemporaireExpireLe { get; set; }

    /// <summary>
    /// Génération de session. Elle avance à chaque action qui révoque les sessions (changement de mot de passe,
    /// désactivation, réinitialisation, changement de rôle) ; un jeton d'une génération antérieure est refusé.
    /// </summary>
    public int GenerationSession { get; set; } = 1;

    /// <summary>Jeton de concurrence (colonne système <c>xmin</c> de PostgreSQL), pour If-Match / ETag.</summary>
    public uint Version { get; set; }

    public DateTimeOffset CreeLe { get; set; }

    /// <summary>Le mot de passe temporaire a-t-il dépassé ses 24 h ?</summary>
    public bool TemporaireExpire(DateTimeOffset maintenant) =>
        TemporaireExpireLe is { } fin && fin <= maintenant;

    /// <summary>Révoque toutes les sessions ouvertes : les jetons portent l'ancienne génération.</summary>
    public void RevoquerSessions() => GenerationSession++;
}
