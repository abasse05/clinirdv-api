using System.Globalization;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Medecins;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Textes d'une fiche médecin pour le journal d'audit (lib/medecins.ts et lib/format.ts) : résumé des horaires,
/// valeurs affichées, différences avant / après, libellés. Mêmes chaînes que le front, caractère pour caractère
/// (tiret demi-cadratin « – », apostrophe « ’ »). Formats écrits à la main : aucune dépendance aux données de culture.
/// </summary>
public static class FormatMedecin
{
    private static readonly string[] JoursAbreges = ["dim.", "lun.", "mar.", "mer.", "jeu.", "ven.", "sam."];
    private static readonly string[] JoursLongs = ["dimanche", "lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi"];
    private static readonly string[] MoisLongs = ["janvier", "février", "mars", "avril", "mai", "juin", "juillet", "août", "septembre", "octobre", "novembre", "décembre"];
    private static readonly string[] MoisAbreges = ["janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc."];

    /// <summary>« 08h », « 08h30 » (<c>formatHeureHoraire</c>).</summary>
    public static string Heure(TimeOnly heure) =>
        heure.Minute == 0
            ? heure.ToString("HH'h'", CultureInfo.InvariantCulture)
            : heure.ToString("HH'h'mm", CultureInfo.InvariantCulture);

    /// <summary>« 08h–12h, 14h–17h » : plages d'un jour.</summary>
    public static string PlagesJour(IEnumerable<PlageHoraire> plages) =>
        string.Join(", ", plages.Select(p => $"{Heure(p.Debut)}–{Heure(p.Fin)}"));

    /// <summary>« Lun – ven », « Lun, mer, ven », « Lun – mer, ven » : jours en suites abrégées (3 jours consécutifs ou plus).</summary>
    public static string Jours(IEnumerable<int> jours)
    {
        var suites = new List<List<int>>();
        foreach (var j in jours.Order())
        {
            if (suites.Count > 0 && suites[^1][^1] + 1 == j) suites[^1].Add(j);
            else suites.Add([j]);
        }
        var morceaux = suites.SelectMany(s => s.Count >= 3
            ? [$"{ReglesHoraires.JourCourt(s[0])} – {ReglesHoraires.JourCourt(s[^1]).ToLowerInvariant()}"]
            : s.Select(j => ReglesHoraires.JourCourt(j).ToLowerInvariant()));
        return Majuscule(string.Join(", ", morceaux));
    }

    /// <summary>
    /// Résumé d'une semaine, jours aux mêmes plages regroupés : « Lun – ven · 08h–12h, 14h–17h » ;
    /// « Lun · 08h–12h, 14h–16h ; mar – ven · 08h–12h, 14h–17h » ; « Aucun horaire ».
    /// </summary>
    public static string ResumeHoraires(IReadOnlyList<PlageHoraire> horaires)
    {
        var groupes = new List<(string Plages, List<int> Jours)>();
        foreach (var jour in ReglesHoraires.JoursSemaine)
        {
            var duJour = horaires.Where(p => p.Jour == jour).OrderBy(p => p.Debut).ToList();
            if (duJour.Count == 0) continue;
            var cle = PlagesJour(duJour);
            var groupe = groupes.FindIndex(g => g.Plages == cle);
            if (groupe >= 0) groupes[groupe].Jours.Add(jour);
            else groupes.Add((cle, [jour]));
        }
        if (groupes.Count == 0) return "Aucun horaire";
        return string.Join(" ; ", groupes.Select((g, i) =>
        {
            var j = Jours(g.Jours);
            return $"{(i == 0 ? j : char.ToLowerInvariant(j[0]) + j[1..])} · {g.Plages}";
        }));
    }

    /// <summary>« 14/12/2026 » (<c>formatDateNumerique</c>).</summary>
    public static string DateNumerique(DateOnly jour) => jour.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>« lun. 7 déc. » (<c>formatJourCourt</c>), jour local d'Abidjan.</summary>
    public static string JourCourt(DateTimeOffset instant)
    {
        var jour = JourClinique.Jour(instant);
        return $"{JoursAbreges[(int)jour.DayOfWeek]} {jour.Day.ToString(CultureInfo.InvariantCulture)} {MoisAbreges[jour.Month - 1]}";
    }

    /// <summary>« lundi 14 décembre » (<c>formatJourDate</c>).</summary>
    public static string JourDate(DateOnly jour) =>
        $"{JoursLongs[(int)jour.DayOfWeek]} {jour.Day.ToString(CultureInfo.InvariantCulture)} {MoisLongs[jour.Month - 1]}";

    /// <summary>
    /// Pourquoi un médecin ne consulte pas : « En congé jusqu’au lundi 14 décembre », « En formation », sinon « Inactif »
    /// (<c>libelleInactivite</c>).
    /// </summary>
    public static string LibelleInactivite(string? motif, DateOnly? dateRetour)
    {
        var texte = string.IsNullOrWhiteSpace(motif) ? "Inactif" : motif.Trim();
        return dateRetour is { } retour ? $"{texte} jusqu’au {JourDate(retour)}" : texte;
    }

    /// <summary>« 09h30 » (<c>formatHeure</c>), heure locale d'Abidjan.</summary>
    public static string HeureRdv(DateTimeOffset instant) => instant.UtcDateTime.ToString("HH'h'mm", CultureInfo.InvariantCulture);

    /// <summary>« Dr N’Guessan Paul » (<c>nomMedecin</c>).</summary>
    public static string NomMedecin(string nom, string prenoms) => $"Dr {nom} {prenoms}";

    /// <summary>Libellé d'un médecin dans le journal : « Dr Koné Mariam · Pédiatrie » (<c>libelleAuditMedecin</c>).</summary>
    public static string LibelleAudit(string nom, string prenoms, string specialite) => $"{NomMedecin(nom, prenoms)} · {specialite}";

    /// <summary>RDV dans une ligne du journal : « mar. 8 déc. 16h30 · Kouassi Aya ».</summary>
    public static string LibelleRdv(RdvPlanifie rdv)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        return $"{JourCourt(rdv.Debut)} {HeureRdv(rdv.Debut)} · {rdv.Patient.Nom} {rdv.Patient.Prenoms}";
    }

    /// <summary>Valeur d'un champ telle qu'affichée : « 30 min », « Lun – ven · 08h–12h », « Actif », « 14/12/2026 ».</summary>
    public static string? Valeur(string champ, DonneesMedecin d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return champ switch
        {
            "nom" => Vide(d.Nom),
            "prenoms" => Vide(d.Prenoms),
            "specialite" => Vide(d.Specialite),
            "dureeCreneau" => $"{d.DureeCreneau.ToString(CultureInfo.InvariantCulture)} min",
            "horaires" => ResumeHoraires(d.Horaires),
            "actif" => d.Actif ? "Actif" : "Inactif",
            "motifInactivite" => Vide(d.MotifInactivite),
            "dateRetour" => d.DateRetour is { } j ? DateNumerique(j) : null,
            _ => throw new ArgumentOutOfRangeException(nameof(champ), champ, "Champ de fiche médecin inconnu."),
        };
    }

    /// <summary>
    /// Champs modifiés (avant / après) et inchangés (<c>diffMedecin</c>). Sans <paramref name="avant"/> (création),
    /// chaque champ renseigné est un changement. Les horaires se comparent plage à plage, pas par leur résumé.
    /// </summary>
    public static (List<ChangementChamp> Changements, List<ChampInchange> Inchanges) Diff(DonneesMedecin? avant, DonneesMedecin apres)
    {
        ArgumentNullException.ThrowIfNull(apres);
        var changements = new List<ChangementChamp>();
        var inchanges = new List<ChampInchange>();
        foreach (var champ in ReglesMedecin.Champs)
        {
            var libelle = ReglesMedecin.Libelles[champ];
            var v1 = avant is null ? null : Valeur(champ, avant);
            var v2 = Valeur(champ, apres);
            var egal = champ == "horaires" && avant is not null
                ? ReglesHoraires.Trier(avant.Horaires).SequenceEqual(ReglesHoraires.Trier(apres.Horaires))
                : v1 == v2;
            if (egal)
            {
                if (avant is not null) inchanges.Add(new ChampInchange { Libelle = libelle, Valeur = v2 });
            }
            else
            {
                changements.Add(new ChangementChamp { Champ = champ, Libelle = libelle, Avant = v1, Apres = v2 });
            }
        }
        return (changements, inchanges);
    }

    /// <summary>
    /// Action du journal : « Création de fiche médecin », « Modification de fiche médecin », suivie de
    /// « · N RDV à reprogrammer (confirmé) » si l'Admin a confirmé des RDV hors horaires.
    /// </summary>
    public static string ActionAudit(bool creation, int rdvConfirmes)
    {
        var action = creation ? "Création de fiche médecin" : "Modification de fiche médecin";
        return rdvConfirmes > 0 ? $"{action} · {rdvConfirmes.ToString(CultureInfo.InvariantCulture)} RDV à reprogrammer (confirmé)" : action;
    }

    /// <summary>Ligne du journal qui liste les RDV confirmés « à reprogrammer » (« mar. 8 déc. 16h30 · Nom Prénoms ; … »).</summary>
    public static ChangementChamp LigneRdvConfirmes(IEnumerable<RdvPlanifie> rdvs) => new()
    {
        Champ = "rdvAReprogrammer",
        Libelle = "RDV à reprogrammer (confirmé)",
        Avant = null,
        Apres = string.Join(" ; ", rdvs.Select(LibelleRdv)),
    };

    private static string? Vide(string? valeur) => string.IsNullOrEmpty(valeur) ? null : valeur;

    private static string Majuscule(string texte) => texte.Length == 0 ? texte : char.ToUpperInvariant(texte[0]) + texte[1..];
}
