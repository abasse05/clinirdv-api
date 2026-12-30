using System.Globalization;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Calendrier de la clinique, fuseau <c>Africa/Abidjan</c>. Abidjan est en <b>UTC+0 toute l'année, sans heure d'été</b> :
/// l'heure locale d'un horaire est donc l'heure UTC d'un rendez-vous, et « aujourd'hui » est le jour UTC (même choix que
/// lib/medecins.ts). C'est le seul endroit qui le suppose : si la clinique changeait de fuseau, tout passerait par ici.
/// </summary>
public static class JourClinique
{
    /// <summary>Jour local d'un instant.</summary>
    public static DateOnly Jour(DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime);

    /// <summary>Jour de la semaine d'un instant : 1 = lundi … 7 = dimanche (<c>jourDeSemaine</c> du front).</summary>
    public static int JourSemaine(DateTimeOffset instant)
    {
        var jour = instant.UtcDateTime.DayOfWeek;
        return jour == DayOfWeek.Sunday ? 7 : (int)jour;
    }

    /// <summary>Minutes écoulées depuis minuit (heure locale) à cet instant.</summary>
    public static int MinutesDepuisMinuit(DateTimeOffset instant) => instant.UtcDateTime.Hour * 60 + instant.UtcDateTime.Minute;

    /// <summary>Jour ISO « AAAA-MM-JJ » valide (le 30 février est refusé), comme <c>estJourIso</c> du front.</summary>
    public static bool EssayerLireJourIso(string? valeur, out DateOnly jour)
    {
        jour = default;
        return valeur is { Length: 10 }
            && valeur.All(c => char.IsAsciiDigit(c) || c == '-')
            && DateOnly.TryParseExact(valeur, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out jour);
    }

    /// <summary>
    /// Jour ISO valide sur lequel on peut calculer une plage (veille, lendemain, mois précédent) : les années 1 et 9999
    /// sont refusées, car <see cref="DateOnly"/> déborderait (exception, donc 500) aux limites du calendrier.
    /// </summary>
    public static bool EssayerLireJourCalculable(string? valeur, out DateOnly jour) =>
        EssayerLireJourIso(valeur, out jour) && jour.Year is > 1 and < 9999;

    /// <summary>Minuit d'un jour, heure de la clinique.</summary>
    public static DateTimeOffset Minuit(DateOnly jour) => new(jour.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
