using System.Globalization;
using CliniRdv.Domaine.Medecins;

namespace CliniRdv.Domaine.Regles;

/// <summary>Plage telle que reçue : <c>null</c> pour un jour qui n'est pas un entier, ou une heure qui n'est pas une chaîne.</summary>
public sealed record PlageSaisie(int? Jour, string? Debut, string? Fin);

/// <summary>Horaires validés et triés, ou erreur (la première, par jour) et message par jour en erreur.</summary>
public sealed record ResultatHoraires(IReadOnlyList<PlageHoraire>? Horaires, string? Erreur, IReadOnlyDictionary<int, string> Jours)
{
    public bool Ok => Horaires is not null;
}

/// <summary>
/// Horaires d'une fiche médecin (lib/medecins.ts : <c>validerHoraires</c>, mêmes messages, même ordre) :
/// heures « hh:mm » de 5 en 5 minutes entre 06h et 21h, fin après le début, au moins un créneau par plage, au plus deux
/// plages par jour, sans chevauchement, et une vraie pause entre elles (deux plages bout à bout sont à réunir).
/// </summary>
public static class ReglesHoraires
{
    public static readonly IReadOnlyList<int> JoursSemaine = [1, 2, 3, 4, 5, 6];
    public static readonly IReadOnlyList<int> DureesCreneau = [10, 15, 20, 30, 45, 60];
    public const int PlagesParJourMax = 2;
    public const int PasMinutes = 5;
    public static readonly TimeOnly Ouverture = new(6, 0);
    public static readonly TimeOnly Fermeture = new(21, 0);

    public const string MessageInvalides = "Horaires invalides.";
    public const string MessagePlageMalFormee = "Horaires invalides : chaque plage a un jour (1 à 6), un début et une fin.";

    private static readonly string[] Courts = ["", "Lun", "Mar", "Mer", "Jeu", "Ven", "Sam", "Dim"];
    private static readonly string[] Longs = ["", "Lundi", "Mardi", "Mercredi", "Jeudi", "Vendredi", "Samedi", "Dimanche"];

    /// <summary>« Lun » … « Sam ».</summary>
    public static string JourCourt(int jour) => Courts[jour];

    /// <summary>« Lundi » … « Samedi ».</summary>
    public static string JourLong(int jour) => Longs[jour];

    /// <summary>
    /// <paramref name="plages"/> <c>null</c> : la valeur reçue n'est pas une liste. <paramref name="dureeCreneau"/> à 0 si
    /// la durée est elle-même invalide (la règle « au moins un créneau » est alors sautée, comme côté front).
    /// </summary>
    public static ResultatHoraires Valider(IReadOnlyList<PlageSaisie>? plages, int dureeCreneau)
    {
        var aucune = new Dictionary<int, string>();
        if (plages is null || plages.Count > JoursSemaine.Count * PlagesParJourMax)
            return new ResultatHoraires(null, MessageInvalides, aucune);
        if (plages.Any(p => p.Jour is not (>= 1 and <= 6) || p.Debut is null || p.Fin is null))
            return new ResultatHoraires(null, MessagePlageMalFormee, aucune);

        var jours = new Dictionary<int, string>();
        foreach (var jour in JoursSemaine)
        {
            var duJour = plages.Where(p => p.Jour == jour).OrderBy(p => p.Debut, StringComparer.Ordinal).ToList();
            string? erreur = null;
            foreach (var p in duJour)
            {
                erreur = ErreurPlage(p.Debut!, p.Fin!, dureeCreneau);
                if (erreur is not null) break;
            }
            if (erreur is null && duJour.Count > PlagesParJourMax) erreur = "deux plages au plus (matin et après-midi).";
            if (erreur is null && duJour.Count == 2)
            {
                var (a, b) = (duJour[0], duJour[1]);
                if (Minutes(a.Fin!) > Minutes(b.Debut!)) erreur = "les deux plages se chevauchent.";
                else if (a.Fin == b.Debut) erreur = "aucune pause entre les deux plages : réunissez-les en une seule.";
            }
            if (erreur is not null) jours[jour] = $"{JourLong(jour)} : {erreur}";
        }
        if (jours.Count > 0) return new ResultatHoraires(null, jours[jours.Keys.Min()], jours);

        var horaires = plages
            .Select(p => new PlageHoraire(p.Jour!.Value, LireHeure(p.Debut!), LireHeure(p.Fin!)))
            .OrderBy(p => p.Jour).ThenBy(p => p.Debut)
            .ToList();
        return new ResultatHoraires(horaires, null, aucune);
    }

    /// <summary>Plages triées par jour puis par début.</summary>
    public static IReadOnlyList<PlageHoraire> Trier(IEnumerable<PlageHoraire> plages) =>
        [.. plages.OrderBy(p => p.Jour).ThenBy(p => p.Debut)];

    /// <summary>« 08:30 » → <see cref="TimeOnly"/> ; l'inverse : <see cref="Ecrire"/>.</summary>
    public static TimeOnly LireHeure(string heure) => TimeOnly.ParseExact(heure, "HH:mm", CultureInfo.InvariantCulture);

    public static string Ecrire(TimeOnly heure) => heure.ToString("HH:mm", CultureInfo.InvariantCulture);

    /// <summary>Erreur d'une plage seule, ou <c>null</c>.</summary>
    private static string? ErreurPlage(string debut, string fin, int dureeCreneau)
    {
        if (!EstHeure(debut) || !EstHeure(fin)) return "heure invalide (format hh:mm).";
        var d = Minutes(debut);
        var f = Minutes(fin);
        if (d % PasMinutes != 0 || f % PasMinutes != 0) return $"les heures vont de {PasMinutes} en {PasMinutes} minutes.";
        if (d < Ouverture.Hour * 60 || f > Fermeture.Hour * 60)
            return $"les consultations ont lieu entre {FormatMedecin.Heure(Ouverture)} et {FormatMedecin.Heure(Fermeture)}.";
        if (f <= d) return "la fin doit suivre le début.";
        if (dureeCreneau > 0 && f - d < dureeCreneau) return $"une plage doit contenir au moins un créneau de {dureeCreneau} min.";
        return null;
    }

    /// <summary>« hh:mm » de 00:00 à 23:59, chiffres ASCII seulement (<c>/^([01]\d|2[0-3]):([0-5]\d)$/</c>).</summary>
    private static bool EstHeure(string valeur) =>
        valeur is [var h1, var h2, ':', var m1, var m2]
        && char.IsAsciiDigit(h1) && char.IsAsciiDigit(h2) && char.IsAsciiDigit(m1) && char.IsAsciiDigit(m2)
        && (h1 - '0') * 10 + (h2 - '0') <= 23 && m1 <= '5';

    /// <summary>Minutes depuis minuit d'une heure « 08:30 » (même calcul que <c>minutesDe</c>, sur une chaîne déjà vérifiée ou non).</summary>
    private static int Minutes(string heure) =>
        heure.Length >= 5 && int.TryParse(heure.AsSpan(0, 2), CultureInfo.InvariantCulture, out var h)
                          && int.TryParse(heure.AsSpan(3, 2), CultureInfo.InvariantCulture, out var m)
            ? h * 60 + m
            : 0;
}
