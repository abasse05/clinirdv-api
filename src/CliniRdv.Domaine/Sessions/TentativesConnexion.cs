namespace CliniRdv.Domaine.Sessions;

/// <summary>
/// Compteur d'échecs pour un couple (adresse IP, e-mail), que le compte existe ou non (regles-auth.md § 3).
/// Un blocage par e-mail seul permettrait de bloquer volontairement le compte d'un collègue.
/// Règles : <see cref="Regles.ReglesBlocage"/>.
/// </summary>
public sealed class TentativesConnexion
{
    public required string AdresseIp { get; set; }

    /// <summary>E-mail normalisé tel que saisi (il peut ne correspondre à aucun compte).</summary>
    public required string Email { get; set; }

    public int NombreEchecs { get; set; }

    /// <summary>Début de la fenêtre de comptage (premier échec de la série).</summary>
    public DateTimeOffset? PremierEchec { get; set; }

    public DateTimeOffset? BloqueJusqua { get; set; }
}
