using System.Globalization;

namespace CliniRdv.Domaine.Regles;

/// <summary>Jours couverts, bornes incluses.</summary>
public sealed record PlageJours(DateOnly Du, DateOnly Au)
{
    public int Jours => Au.DayNumber - Du.DayNumber + 1;
}

/// <summary>RDV d'une tranche d'une heure (« 08:00 » = de 08h00 à 08h59).</summary>
public sealed record TotalHeure(string Heure, int Total);

/// <summary>RDV d'un jour.</summary>
public sealed record TotalJour(DateOnly Jour, int Total);

/// <summary>
/// Périodes de la vue d'ensemble Admin (docs/api/regles-statistiques.md, § 1 à 3) : lecture de la demande
/// (<c>lireDemande</c> de la route BFF, <c>plagePeriode</c> de lib/periodes.ts), période de comparaison
/// (<c>periodePrecedente</c>) et jours ou heures à zéro. Les comptages, eux, sont faits en SQL.
/// </summary>
public static class ReglesStatistiques
{
    public const int PlageMaxJours = 31;

    /// <summary>Tranches toujours présentes en vue Jour : de 08h à 16h (le dernier créneau commence avant 17h).</summary>
    public const int PremiereHeure = 8;
    public const int DerniereHeure = 16;

    /// <summary>
    /// Deux formes, jamais mêlées : <c>periode</c> + <c>date</c>, ou <c>du</c> + <c>au</c>. Un paramètre absent vaut
    /// <c>null</c> (une chaîne vide est un paramètre présent, donc invalide). Renvoie la plage, ou le message du 400.
    /// </summary>
    public static (PlageJours? Plage, string? Erreur) LireDemande(string? periode, string? date, string? du, string? au)
    {
        if (periode is null && date is null) return LirePlageLibre(du, au);
        if (du is not null || au is not null)
            return (null, "Utilisez soit « periode » et « date », soit « du » et « au », pas les deux.");
        if (periode is not ("jour" or "semaine" or "mois"))
            return (null, "Le paramètre « periode » doit valoir jour, semaine ou mois.");
        if (!JourClinique.EssayerLireJourCalculable(date, out var jour))
            return (null, "Le paramètre « date » est obligatoire avec « periode », au format AAAA-MM-JJ.");
        return (periode switch
        {
            "jour" => new PlageJours(jour, jour),
            "semaine" => Semaine(jour),
            _ => Mois(jour),
        }, null);
    }

    private static (PlageJours?, string?) LirePlageLibre(string? du, string? au)
    {
        if (!JourClinique.EssayerLireJourCalculable(du, out var debut) || !JourClinique.EssayerLireJourCalculable(au, out var fin))
            return (null, "Les paramètres « du » et « au » sont obligatoires, au format AAAA-MM-JJ.");
        var plage = new PlageJours(debut, fin);
        if (plage.Jours < 1) return (null, "La date « du » doit précéder ou égaler la date « au ».");
        if (plage.Jours > PlageMaxJours) return (null, $"La période demandée dépasse {PlageMaxJours} jours.");
        return (plage, null);
    }

    /// <summary>Du lundi au samedi : la clinique est fermée le dimanche, qui appartient à la semaine qu'il termine.</summary>
    public static PlageJours Semaine(DateOnly jour)
    {
        var lundi = ReglesDemo.Lundi(jour);
        return new PlageJours(lundi, lundi.AddDays(5));
    }

    /// <summary>Du 1er au dernier jour du mois civil.</summary>
    public static PlageJours Mois(DateOnly jour)
    {
        var premier = new DateOnly(jour.Year, jour.Month, 1);
        return new PlageJours(premier, premier.AddMonths(1).AddDays(-1));
    }

    /// <summary>
    /// Période de comparaison : un mois civil complet se compare au mois civil précédent ; toute autre plage, à la même
    /// plage décalée d'un nombre entier de semaines (arrondi supérieur), pour comparer les mêmes jours ouvrés.
    /// </summary>
    public static PlageJours Precedente(PlageJours plage)
    {
        ArgumentNullException.ThrowIfNull(plage);
        if (plage == Mois(plage.Du)) return Mois(plage.Du.AddDays(-1));
        var decalage = (plage.Jours + 6) / 7 * 7;
        return new PlageJours(plage.Du.AddDays(-decalage), plage.Au.AddDays(-decalage));
    }

    /// <summary>Un élément par jour d'ouverture de la plage (dimanches exclus), jours sans RDV compris.</summary>
    public static IReadOnlyList<TotalJour> ParJour(PlageJours plage, IReadOnlyDictionary<DateOnly, int> totaux)
    {
        ArgumentNullException.ThrowIfNull(plage);
        ArgumentNullException.ThrowIfNull(totaux);
        return [.. Enumerable.Range(0, plage.Jours).Select(plage.Du.AddDays)
            .Where(j => j.DayOfWeek != DayOfWeek.Sunday)
            .Select(j => new TotalJour(j, totaux.GetValueOrDefault(j)))];
    }

    /// <summary>Tranches d'une heure de 08h à 16h, élargies si un RDV commence en dehors, tranches à zéro comprises.</summary>
    public static IReadOnlyList<TotalHeure> ParHeure(IReadOnlyDictionary<int, int> totaux)
    {
        ArgumentNullException.ThrowIfNull(totaux);
        var premiere = totaux.Keys.Append(PremiereHeure).Min();
        var derniere = totaux.Keys.Append(DerniereHeure).Max();
        return [.. Enumerable.Range(premiere, derniere - premiere + 1)
            .Select(h => new TotalHeure(string.Create(CultureInfo.InvariantCulture, $"{h:D2}:00"), totaux.GetValueOrDefault(h)))];
    }
}
