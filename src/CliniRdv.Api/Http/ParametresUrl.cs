namespace CliniRdv.Api.Http;

/// <summary>Lecture des paramètres d'URL comme <c>URLSearchParams.get</c> du BFF.</summary>
public static class ParametresUrl
{
    /// <summary>Première valeur du paramètre, <c>null</c> s'il est absent, chaîne vide pour « ?nom= ».</summary>
    public static string? Premier(this IQueryCollection requete, string nom)
    {
        ArgumentNullException.ThrowIfNull(requete);
        return requete.TryGetValue(nom, out var valeurs) ? valeurs.FirstOrDefault() ?? "" : null;
    }
}
