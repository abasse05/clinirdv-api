using System.Globalization;
using System.Text.RegularExpressions;

namespace CliniRdv.Api.Http;

/// <summary>
/// Concurrence optimiste par en-têtes HTTP (regles-rendez-vous.md § 6) : chaque ressource versionnée est renvoyée avec
/// <c>ETag: "&lt;version&gt;"</c> ; toute mutation doit renvoyer cette version dans <c>If-Match</c>. La version est la
/// colonne système <c>xmin</c> de PostgreSQL : opaque pour le client, qui la recopie telle quelle.
/// </summary>
public static partial class IfMatch
{
    private const string MessageInvalide = "En-tête If-Match obligatoire : la version de l’élément, entre guillemets (ETag fort).";

    /// <summary>
    /// Version attendue, lue dans <c>If-Match</c> (même règle que <c>lireIfMatch</c> du BFF) : un seul ETag fort, entre
    /// guillemets, de caractères visibles. Absent, faible (<c>W/"…"</c>), <c>*</c>, plusieurs valeurs → 400.
    /// Une version bien formée mais inconnue n'est pas une erreur de forme : elle donnera 409 <c>version-perimee</c>.
    /// </summary>
    public static bool EssayerLire(HttpRequest requete, out string version, out IResult? erreur)
    {
        version = "";
        erreur = null;
        var valeurs = requete.Headers.IfMatch;
        var correspondance = valeurs.Count == 1 ? EtagFort().Match(valeurs[0]!.Trim()) : Match.Empty;
        if (!correspondance.Success)
        {
            erreur = Problemes.RequeteInvalide(MessageInvalide);
            return false;
        }
        version = correspondance.Groups[1].Value;
        return true;
    }

    /// <summary>Pose l'en-tête <c>ETag</c> de la réponse.</summary>
    public static void PoserEtag(HttpContext contexte, uint version) =>
        contexte.Response.Headers.ETag = $"\"{version.ToString(CultureInfo.InvariantCulture)}\"";

    /// <summary>ETag fort (RFC 9110, etagc) : caractères visibles hors guillemet et espace.</summary>
    [GeneratedRegex("""^"([\x21\x23-\x7E]{1,200})"$""")]
    private static partial Regex EtagFort();
}
