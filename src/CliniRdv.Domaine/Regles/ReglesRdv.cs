using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Règles des changements d'un RDV existant (portage de lib/regles-rdv.ts ; regles-rendez-vous.md § 7 à 10 et 13) : la
/// machine à états du statut, l'arrivée en salle d'attente et la reprogrammation. Chaque fonction renvoie la première
/// règle qui refuse l'action, dans l'ordre du cahier des charges, ou <c>null</c>. « Maintenant » est passé en paramètre.
/// <code>
///              ┌──────────── Honore ─────┐
///  Planifie ───┼──────────── Absent ─────┼──► restauration (5 min, même auteur) ──► Planifie
///              └──────────── Annule ─────┘
/// </code>
/// </summary>
public static class ReglesRdv
{
    /// <summary>Délai pendant lequel l'auteur d'un changement de statut peut l'annuler (« Annuler » du toast).</summary>
    public static readonly TimeSpan DelaiRestauration = TimeSpan.FromMinutes(5);

    /// <summary>Un RDV a commencé quand son début est atteint (un début égal à maintenant compte comme commencé).</summary>
    public static bool Commence(Rdv rdv, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        return rdv.Debut <= maintenant;
    }

    /// <summary>
    /// Honoré : planifié, et commencé ou patient déjà en salle d'attente (la consultation peut commencer plus tôt).
    /// Absent : planifié, patient non arrivé, et commencé. Pas de borne basse : un RDV de la veille se régularise encore.
    /// </summary>
    public static RaisonRefus? RefusStatut(Rdv rdv, StatutRdv cible, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        if (cible is not (StatutRdv.Honore or StatutRdv.Absent))
            throw new ArgumentOutOfRangeException(nameof(cible), cible, "Seuls Honoré et Absent passent par le changement de statut.");
        if (rdv.Statut != StatutRdv.Planifie) return RaisonRefus.StatutNonPlanifie;
        if (cible == StatutRdv.Honore) return Commence(rdv, maintenant) || rdv.ArriveLe is not null ? null : RaisonRefus.PasCommence;
        if (rdv.ArriveLe is not null) return RaisonRefus.PatientArrive;
        return Commence(rdv, maintenant) ? null : RaisonRefus.PasCommence;
    }

    /// <summary>Annulation : planifié, pas terminé (fin &gt; maintenant), patient non arrivé (annuler d'abord son arrivée).</summary>
    public static RaisonRefus? RefusAnnulation(Rdv rdv, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        if (rdv.Statut != StatutRdv.Planifie) return RaisonRefus.StatutNonPlanifie;
        if (rdv.Fin <= maintenant) return RaisonRefus.RdvTermine;
        if (rdv.ArriveLe is not null) return RaisonRefus.PatientArrive;
        return null;
    }

    /// <summary>
    /// Arrivée (<paramref name="arrivee"/> vrai) ou son retrait : planifié, du jour même (heure d'Abidjan), patient pas
    /// encore arrivé (pour la noter) ou déjà arrivé (pour la retirer).
    /// </summary>
    public static RaisonRefus? RefusArrivee(Rdv rdv, bool arrivee, DateOnly aujourdhui)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        if (rdv.Statut != StatutRdv.Planifie) return RaisonRefus.StatutNonPlanifie;
        if (JourClinique.Jour(rdv.Debut) != aujourdhui) return RaisonRefus.PasAujourdhui;
        if (arrivee && rdv.ArriveLe is not null) return RaisonRefus.DejaArrive;
        if (!arrivee && rdv.ArriveLe is null) return RaisonRefus.NonArrive;
        return null;
    }

    /// <summary>
    /// Restauration, dans cet ordre : un changement mémorisé existe, le RDV n'est pas planifié et rien n'a changé depuis
    /// (<c>aucun-changement</c>) ; même auteur ; dans les 5 minutes (exactement 5 min : encore permis) ; pour une
    /// annulation, créneau pas repris par un autre RDV non annulé du même médecin au même instant.
    /// </summary>
    public static RaisonRefus? RefusRestauration(Rdv rdv, ChangementStatutRdv? changement, Guid auteurId, DateTimeOffset maintenant, bool creneauPris)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        if (changement is null || rdv.Statut == StatutRdv.Planifie || changement.VersionApres != rdv.Version) return RaisonRefus.AucunChangement;
        if (changement.AuteurId != auteurId) return RaisonRefus.RestaurationAutreAuteur;
        if (maintenant - changement.FaitLe > DelaiRestauration) return RaisonRefus.RestaurationExpiree;
        if (rdv.Statut == StatutRdv.Annule && creneauPris) return RaisonRefus.CreneauRepris;
        return null;
    }

    /// <summary>
    /// Reprogrammation (même RDV, même médecin) : planifié, pas encore commencé, patient pas en salle d'attente. Le
    /// nouveau créneau passe ensuite les contrôles de la prise (<see cref="ReglesCreneau"/>), après <c>creneau-identique</c>.
    /// </summary>
    public static RaisonRefus? RefusReprogrammation(Rdv rdv, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        if (rdv.Statut != StatutRdv.Planifie) return RaisonRefus.StatutNonPlanifie;
        if (Commence(rdv, maintenant)) return RaisonRefus.RdvCommence;
        if (rdv.ArriveLe is not null) return RaisonRefus.PatientArrive;
        return null;
    }
}
