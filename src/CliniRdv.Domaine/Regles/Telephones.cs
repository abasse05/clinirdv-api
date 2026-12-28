using System.Text.RegularExpressions;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Numéros ivoiriens (lib/phone.ts) : 10 chiffres depuis 2021, précédés de l'indicatif +225. Préfixes 01, 05, 07
/// (mobiles) et 21, 25, 27 (fixes). Un numéro trop long n'est jamais tronqué : il est refusé.
/// </summary>
public static partial class Telephones
{
    public static readonly IReadOnlyList<string> Prefixes = ["01", "05", "07", "21", "25", "27"];

    /// <summary>Chiffres seuls, indicatif 225 retiré s'il est suivi d'au moins 10 chiffres (<c>digitsOnly</c>).</summary>
    public static string ChiffresSeuls(string valeur)
    {
        ArgumentNullException.ThrowIfNull(valeur);
        var chiffres = NonChiffres().Replace(valeur, "");
        return chiffres.StartsWith("225", StringComparison.Ordinal) && chiffres.Length >= 13 ? chiffres[3..] : chiffres;
    }

    /// <summary>Message d'erreur en français, ou <c>null</c> si le numéro est valide (<c>phoneError</c>, mêmes messages).</summary>
    public static string? Erreur(string valeur)
    {
        var chiffres = ChiffresSeuls(valeur);
        if (chiffres.Length == 0) return "Le numéro de téléphone est obligatoire.";
        // Numéro d'exemple en espaces insécables, comme le front.
        if (chiffres.Length < 10) return "Le numéro doit avoir 10 chiffres, par exemple 07\u00a008\u00a012\u00a034\u00a056.";
        if (chiffres.Length > 10) return "Le numéro doit comporter 10 chiffres.";
        if (!Prefixes.Contains(chiffres[..2])) return "Le numéro doit commencer par 01, 05, 07, 21, 25 ou 27.";
        return null;
    }

    /// <summary>« +2250708123456 » (<c>toE164</c>) ; valider d'abord avec <see cref="Erreur"/>.</summary>
    public static string VersE164(string valeur) => $"+225{ChiffresSeuls(valeur)}";

    /// <summary>« 07 08 12 34 56 » (<c>formatLocal</c>).</summary>
    public static string Local(string valeur) => ParPaires().Replace(ChiffresSeuls(valeur), "$1 ");

    /// <summary>« +225 07 08 12 34 56 » (<c>formatInternational</c>), valeur affichée dans le journal.</summary>
    public static string Affiche(string valeur) => $"+225 {Local(valeur)}";

    // [0-9] et non \d : en .NET, \d reconnaît aussi les chiffres non latins (arabes, devanagari…), pas en JavaScript.
    [GeneratedRegex("[^0-9]")]
    private static partial Regex NonChiffres();

    [GeneratedRegex("([0-9]{2})(?=[0-9])")]
    private static partial Regex ParPaires();
}
