using System.Globalization;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// RDV « à reprogrammer » d'un médecin (lib/medecins.ts : <c>dansHoraires</c>, <c>rdvAReprogrammer</c>,
/// <c>nouveauxAReprogrammer</c>, <c>reprogrammationConfirmee</c>, <c>lireRdvConfirmes</c>) : ses RDV <c>Planifie</c> pas
/// encore commencés qui ne tiennent plus dans ses horaires, ou tous s'il est inactif. Aucun RDV n'est jamais annulé ni
/// déplacé automatiquement. Un RDV resté dans une plage mais décalé par rapport à une nouvelle grille (autre durée de
/// créneau) n'est pas concerné : l'occupation des créneaux se calcule par chevauchement.
/// </summary>
public static class ReglesReprogrammation
{
    /// <summary>Taille maximale de <c>rdvConfirmes</c> dans le corps d'une modification.</summary>
    public const int ConfirmesMax = 500;

    /// <summary>Le RDV tient-il entièrement dans une plage de son jour ? Un RDV qui finirait le lendemain ne tient dans aucune.</summary>
    public static bool DansHoraires(IEnumerable<PlageHoraire> horaires, DateTimeOffset debut, DateTimeOffset fin)
    {
        var jour = JourClinique.JourSemaine(debut);
        var d = JourClinique.MinutesDepuisMinuit(debut);
        var f = d + (int)Math.Round((fin - debut).TotalMinutes);
        return horaires.Any(p => p.Jour == jour && Minutes(p.Debut) <= d && f <= Minutes(p.Fin));
    }

    /// <summary>RDV à reprogrammer d'un médecin dans l'état (<paramref name="actif"/>, <paramref name="horaires"/>), triés par début.</summary>
    public static IReadOnlyList<RdvPlanifie> AReprogrammer(Guid medecinId, bool actif, IReadOnlyList<PlageHoraire> horaires,
        IEnumerable<RdvPlanifie> rdvs, DateTimeOffset maintenant) =>
        [.. rdvs
            .Where(r => r.MedecinId == medecinId
                && r.Statut == StatutRdv.Planifie
                && r.Debut > maintenant
                && (!actif || !DansHoraires(horaires, r.Debut, r.Fin)))
            .OrderBy(r => r.Debut)];

    /// <summary>
    /// RDV qu'une modification ferait passer « à reprogrammer » : à reprogrammer après, mais pas avant. Seuls ceux-là
    /// demandent une confirmation (un médecin déjà inactif dont on change le motif ne redemande rien).
    /// </summary>
    public static IReadOnlyList<RdvPlanifie> NouveauxAReprogrammer(Guid medecinId, DonneesMedecin avant, DonneesMedecin apres,
        IReadOnlyCollection<RdvPlanifie> rdvs, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(avant);
        ArgumentNullException.ThrowIfNull(apres);
        var deja = AReprogrammer(medecinId, avant.Actif, avant.Horaires, rdvs, maintenant).Select(r => r.Id).ToHashSet();
        return [.. AReprogrammer(medecinId, apres.Actif, apres.Horaires, rdvs, maintenant).Where(r => !deja.Contains(r.Id))];
    }

    /// <summary>Tous les RDV signalés ont-ils été vus et confirmés ? (identifiants comparés comme des GUID, sans casse.)</summary>
    public static bool Confirmee(IEnumerable<RdvPlanifie> signales, IEnumerable<string> confirmes)
    {
        var vus = confirmes.Select(c => Guid.TryParse(c, out var id) ? id : Guid.Empty).ToHashSet();
        return signales.All(r => vus.Contains(r.Id));
    }

    /// <summary>Identifiant acceptable dans <c>rdvConfirmes</c> : <c>[A-Za-z0-9_-]{1,64}</c>.</summary>
    public static bool IdentifiantValide(string? valeur) =>
        valeur is { Length: >= 1 and <= 64 } && valeur.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary>
    /// Phrase du 409 <c>rdv-a-reprogrammer</c> : le nombre de RDV, et le rappel qu'aucun ne sera annulé
    /// (<c>rdvAReprogrammerProbleme</c> de lib/server/medecins.ts).
    /// </summary>
    public static string Detail(int nombre, bool desactivation)
    {
        var n = $"{nombre.ToString(CultureInfo.InvariantCulture)} {(nombre >= 2 ? "rendez-vous planifiés" : "rendez-vous planifié")}";
        return desactivation
            ? $"{n} à venir avec ce médecin. Aucun ne sera annulé : confirmez pour les signaler « à reprogrammer »."
            : $"{n} à venir {(nombre > 1 ? "sortent" : "sort")} des nouveaux horaires. Aucun ne sera annulé : confirmez pour les signaler « à reprogrammer ».";
    }

    private static int Minutes(TimeOnly heure) => heure.Hour * 60 + heure.Minute;
}
