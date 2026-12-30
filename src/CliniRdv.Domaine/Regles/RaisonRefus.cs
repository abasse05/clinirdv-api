namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Raison stable d'un refus 409 <c>etat-incompatible</c> ou 422 <c>creneau-invalide</c> (extension <c>raison</c>,
/// <c>RAISONS_REFUS</c> de lib/types.ts) et sa phrase prête à afficher, sans donnée patient (<c>MESSAGES_REFUS</c> de
/// lib/regles-rdv.ts, au caractère près).
/// </summary>
public sealed record RaisonRefus(string Code, string Message)
{
    // Statut, annulation
    public static readonly RaisonRefus StatutNonPlanifie = new("statut-non-planifie", "Ce rendez-vous n’est plus planifié : son statut ne peut plus être changé.");
    public static readonly RaisonRefus PasCommence = new("pas-commence", "Ce rendez-vous n’a pas encore commencé.");
    public static readonly RaisonRefus PatientArrive = new("patient-arrive", "Le patient est en salle d’attente : annulez d’abord son arrivée.");
    public static readonly RaisonRefus RdvTermine = new("rdv-termine", "Ce rendez-vous est passé : il ne peut plus être annulé.");

    // Restauration
    public static readonly RaisonRefus AucunChangement = new("aucun-changement", "Aucun changement de statut à annuler sur ce rendez-vous.");
    public static readonly RaisonRefus RestaurationAutreAuteur = new("restauration-autre-auteur", "Seule la personne qui a changé le statut peut annuler ce changement.");
    public static readonly RaisonRefus RestaurationExpiree = new("restauration-expiree", "Le délai pour annuler ce changement est dépassé.");
    public static readonly RaisonRefus CreneauRepris = new("creneau-repris", "Ce créneau a été repris par un autre rendez-vous : l’annulation ne peut plus être retirée.");

    // Arrivée en salle d'attente
    public static readonly RaisonRefus PasAujourdhui = new("pas-aujourdhui", "L’arrivée d’un patient ne se note que le jour de son rendez-vous.");
    public static readonly RaisonRefus DejaArrive = new("deja-arrive", "Ce patient est déjà en salle d’attente.");
    public static readonly RaisonRefus NonArrive = new("non-arrive", "L’arrivée de ce patient n’est pas enregistrée.");

    // Reprogrammation (409 etat-incompatible)
    public static readonly RaisonRefus RdvCommence = new("rdv-commence", "Ce rendez-vous a déjà commencé : il ne peut plus être déplacé.");

    // Créneau demandé (422 creneau-invalide), création et reprogrammation
    public static readonly RaisonRefus MedecinInactif = new("medecin-inactif", "Ce médecin ne consulte pas en ce moment : choisissez un autre médecin.");
    public static readonly RaisonRefus CreneauPasse = new("creneau-passe", "Ce créneau est déjà passé : choisissez-en un autre.");
    public static readonly RaisonRefus CreneauDimanche = new("creneau-dimanche", "La clinique est fermée le dimanche : choisissez un autre jour.");
    public static readonly RaisonRefus CreneauTropLoin = new("creneau-trop-loin", "Un rendez-vous se prend au plus 90 jours à l’avance.");
    public static readonly RaisonRefus CreneauHorsHoraires = new("creneau-hors-horaires", "Ce créneau ne fait pas partie des horaires de consultation du médecin.");
    public static readonly RaisonRefus CreneauIdentique = new("creneau-identique", "Le rendez-vous est déjà à cette heure : choisissez un autre créneau.");

    /// <summary>Toutes les raisons, dans l'ordre de <c>RAISONS_REFUS</c>.</summary>
    public static readonly IReadOnlyList<RaisonRefus> Toutes =
    [
        StatutNonPlanifie, PasCommence, PatientArrive, RdvTermine,
        AucunChangement, RestaurationAutreAuteur, RestaurationExpiree, CreneauRepris,
        PasAujourdhui, DejaArrive, NonArrive,
        RdvCommence,
        MedecinInactif, CreneauPasse, CreneauDimanche, CreneauTropLoin, CreneauHorsHoraires, CreneauIdentique,
    ];
}
