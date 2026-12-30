using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Recalage des RDV de démonstration sur la semaine courante. La démo du front est écrite autour du lundi 7 décembre
/// 2026, 09h20 ; l'API, elle, garde l'heure réelle. Les RDV de démo sont donc décalés d'un nombre entier de semaines (même
/// jour de la semaine, même heure), puis leur statut est remis en accord avec « maintenant » :
/// <list type="bullet">
/// <item>un RDV annulé reste annulé ;</item>
/// <item>un RDV fini (fin ≤ maintenant) encore planifié dans la démo devient Honoré, ou Absent pour environ un sur dix,
///   choisi d'après son identifiant (le même à chaque recalage) ;</item>
/// <item>un RDV pas encore fini redevient Planifié, même s'il était Honoré ou Absent dans la démo.</item>
/// </list>
/// </summary>
public static class ReglesDemo
{
    /// <summary>Lundi de la semaine de référence de la démo du front (« aujourd'hui » = lundi 7 décembre 2026).</summary>
    public static readonly DateOnly LundiReference = new(2026, 12, 7);

    /// <summary>Lundi de la semaine d'un jour (le dimanche appartient à la semaine qui finit ce jour-là).</summary>
    public static DateOnly Lundi(DateOnly jour)
    {
        var rang = jour.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)jour.DayOfWeek;
        return jour.AddDays(1 - rang);
    }

    /// <summary>Décalage à appliquer aux dates de la démo : un multiple de 7 jours (négatif avant la semaine de référence).</summary>
    public static TimeSpan Decalage(DateTimeOffset maintenant) =>
        TimeSpan.FromDays(Lundi(JourClinique.Jour(maintenant)).DayNumber - LundiReference.DayNumber);

    /// <summary>Statut d'un RDV de démo une fois décalé (fin déjà décalée), par rapport à l'heure réelle.</summary>
    public static StatutRdv StatutRecale(StatutRdv statutDemo, DateTimeOffset fin, DateTimeOffset maintenant, string idDemo)
    {
        if (statutDemo == StatutRdv.Annule) return StatutRdv.Annule;
        if (fin > maintenant) return StatutRdv.Planifie;
        return statutDemo == StatutRdv.Planifie ? (EstAbsent(idDemo) ? StatutRdv.Absent : StatutRdv.Honore) : statutDemo;
    }

    /// <summary>Tirage déterministe (pas de <c>GetHashCode</c>, qui change à chaque exécution) : un identifiant sur dix environ.</summary>
    public static bool EstAbsent(string idDemo)
    {
        ArgumentNullException.ThrowIfNull(idDemo);
        return idDemo.Sum(c => c) % 10 == 0;
    }
}
