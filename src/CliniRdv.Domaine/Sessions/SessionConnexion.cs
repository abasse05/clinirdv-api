using CliniRdv.Domaine.Comptes;

namespace CliniRdv.Domaine.Sessions;

/// <summary>
/// Session ouverte par une connexion réussie (claim <c>sid</c> du jeton d'accès). Elle regroupe la chaîne de
/// jetons de rafraîchissement issus de cette connexion (rotation) et meurt au plus tard 8 h après l'ouverture.
/// </summary>
public sealed class SessionConnexion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UtilisateurId { get; set; }

    public Utilisateur Utilisateur { get; set; } = null!;

    public DateTimeOffset OuverteLe { get; set; }

    /// <summary>Plafond absolu (ouverture + 8 h), quelle que soit l'activité.</summary>
    public DateTimeOffset ExpireLe { get; set; }

    /// <summary>Génération de session du compte au moment de l'ouverture (ou du dernier changement de mot de passe).</summary>
    public int Generation { get; set; }

    /// <summary>Déconnexion, ou réutilisation suspecte d'un jeton de rafraîchissement.</summary>
    public DateTimeOffset? RevoqueeLe { get; set; }

    public string? AdresseIp { get; set; }

    public List<JetonRafraichissement> Jetons { get; set; } = [];
}
