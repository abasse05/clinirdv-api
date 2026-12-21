using System.Globalization;
using System.Text;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Règles du mot de passe choisi par l'utilisateur : portage exact de <c>lib/mot-de-passe.ts</c> du front
/// (mêmes bornes, mêmes messages, même ordre). Cahier des charges : regles-auth.md § 5.
/// </summary>
public static class ReglesMotDePasse
{
    public const int LongueurMin = 10;

    /// <summary>Comme à la connexion : au-delà, 400.</summary>
    public const int LongueurMax = 256;

    public const string MessageActuelRequis = "Saisissez votre mot de passe actuel.";
    public const string MessageActuelIncorrect = "Mot de passe actuel incorrect.";

    /// <summary>
    /// Message d'erreur du nouveau mot de passe, ou <c>null</c>. Ordre : vide, trop long, longueur, majuscule,
    /// chiffre, identique au temporaire (<paramref name="egalAuTemporaire"/>), identique à l'actuel (<paramref name="egalAActuel"/>).
    /// </summary>
    public static string? Erreur(string? nouveau, bool egalAuTemporaire = false, bool egalAActuel = false)
    {
        if (string.IsNullOrEmpty(nouveau)) return "Choisissez un mot de passe.";
        // Le front compare String.length (unités UTF-16) : string.Length fait de même.
        if (nouveau.Length > LongueurMax) return $"{LongueurMax} caractères au plus.";
        // Le minimum se compte en caractères Unicode ([...nouveau].length) : en runes, ici.
        if (nouveau.EnumerateRunes().Count() < LongueurMin) return $"Le mot de passe doit contenir au moins {LongueurMin} caractères.";
        if (!Contient(nouveau, UnicodeCategory.UppercaseLetter)) return "Le mot de passe doit contenir au moins une majuscule.";
        if (!Contient(nouveau, UnicodeCategory.DecimalDigitNumber)) return "Le mot de passe doit contenir au moins un chiffre.";
        if (egalAuTemporaire) return "Choisissez un mot de passe différent du mot de passe temporaire.";
        if (egalAActuel) return "Choisissez un mot de passe différent de l’actuel.";
        return null;
    }

    /// <summary>Forme du mot de passe actuel (écran Compte) : message d'erreur (vide, trop long), ou <c>null</c>.</summary>
    public static string? ErreurActuel(string? actuel)
    {
        if (string.IsNullOrEmpty(actuel)) return MessageActuelRequis;
        if (actuel.Length > LongueurMax) return $"{LongueurMax} caractères au plus.";
        return null;
    }

    /// <summary>Équivalent de <c>/\p{Lu}/u</c> ou <c>/\p{Nd}/u</c> : parcourt les runes, plans supplémentaires compris.</summary>
    private static bool Contient(string texte, UnicodeCategory categorie)
    {
        foreach (var rune in texte.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) == categorie) return true;
        }
        return false;
    }
}
