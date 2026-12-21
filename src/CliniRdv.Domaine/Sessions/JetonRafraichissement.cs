namespace CliniRdv.Domaine.Sessions;

/// <summary>
/// Jeton de rafraîchissement. Seule son empreinte SHA-256 est stockée : une fuite de la base ne donne aucun jeton
/// utilisable. Usage unique (rotation) : chaque rafraîchissement le marque utilisé et en émet un nouveau.
/// </summary>
public sealed class JetonRafraichissement
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid SessionId { get; set; }

    public SessionConnexion Session { get; set; } = null!;

    /// <summary>SHA-256 du jeton (32 octets).</summary>
    public required byte[] Empreinte { get; set; }

    public DateTimeOffset CreeLe { get; set; }

    /// <summary>Fin de validité par inactivité (30 min), bornée par la fin de la session.</summary>
    public DateTimeOffset ExpireLe { get; set; }

    /// <summary>Utilisé pour un rafraîchissement : le présenter de nouveau est une réutilisation.</summary>
    public DateTimeOffset? UtiliseLe { get; set; }

    /// <summary>Retiré sans soupçon (remplacé lors d'un changement de mot de passe) : simplement refusé.</summary>
    public DateTimeOffset? RevoqueLe { get; set; }

    /// <summary>Jeton de concurrence (<c>xmin</c>) : deux rafraîchissements simultanés ne consomment pas deux fois le même jeton.</summary>
    public uint Version { get; set; }
}
