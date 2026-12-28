using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace CliniRdv.Domaine.Regles;

/// <summary>Textes saisis et noms de personnes (lib/patients.ts : <c>nettoyerTexte</c>, <c>normaliserNom</c>).</summary>
public static partial class Noms
{
    /// <summary>Ordre alphabétique français (accents, casse), comme <c>localeCompare(…, "fr")</c> côté front.</summary>
    public static readonly StringComparer Francais = StringComparer.Create(CultureInfo.GetCultureInfo("fr-FR"), ignoreCase: false);

    /// <summary>
    /// Ordre français sans tenir compte des accents ni des majuscules (« kouassi » = « Kouassi » = « Kouassï ») :
    /// <c>Intl.Collator("fr", { sensitivity: "base" })</c> côté front, collation <c>fr_base</c> côté PostgreSQL.
    /// </summary>
    public static readonly StringComparer FrancaisBase =
        StringComparer.Create(CultureInfo.GetCultureInfo("fr-FR"), CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    /// <summary>Espaces multiples réduits à un seul, début et fin retirés.</summary>
    public static string NettoyerTexte(string valeur) => Espaces().Replace(valeur, " ").Trim();

    /// <summary>
    /// Forme de comparaison d'un nom : sans accent, en minuscules, apostrophes retirées, traits d'union et points en
    /// espaces. « N’Guessan » → « nguessan », « Jean-Marc » → « jean marc ».
    /// </summary>
    public static string NormaliserNom(string valeur)
    {
        var sansAccent = Marques().Replace(valeur.Normalize(NormalizationForm.FormD), "");
        var texte = Apostrophes().Replace(sansAccent.ToLowerInvariant(), "");
        texte = TiretsEtPoints().Replace(texte, " ");
        return NettoyerTexte(texte);
    }

    /// <summary>« Dr Koné Mariam » → « Koné Mariam » (le titre saisi au début est retiré).</summary>
    public static string SansDr(string valeur) => PrefixeDr().Replace(valeur, "");

    /// <summary>Lettres, espaces, apostrophes, points et traits d'union, en commençant par une lettre (« N’Guessan »).</summary>
    public static bool EstNomValide(string valeur) => Nom().IsMatch(valeur);

    // [GeneratedRegex] : l'expression est compilée en C# au build (source generator), sans coût au premier appel.
    [GeneratedRegex(@"\s+")]
    private static partial Regex Espaces();

    [GeneratedRegex(@"\p{M}")]
    private static partial Regex Marques();

    [GeneratedRegex("['’‘`]")]
    private static partial Regex Apostrophes();

    [GeneratedRegex("[-.]")]
    private static partial Regex TiretsEtPoints();

    [GeneratedRegex(@"^Dr\.?\s+", RegexOptions.IgnoreCase)]
    private static partial Regex PrefixeDr();

    [GeneratedRegex(@"^[\p{L}\p{M}][\p{L}\p{M} '’.-]*$")]
    private static partial Regex Nom();
}
