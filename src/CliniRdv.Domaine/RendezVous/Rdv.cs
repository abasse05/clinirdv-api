using System.Globalization;

namespace CliniRdv.Domaine.RendezVous;

/// <summary>
/// Rendez-vous (docs/api/regles-rendez-vous.md). Nommé <c>Rdv</c> et non <c>RendezVous</c> : le nom de l'espace de noms
/// est déjà pris, et C# confondrait les deux.
/// <para>
/// Le RDV ne <b>recopie</b> ni l'identité du patient ni celle du médecin : il garde leurs identifiants, et les lectures
/// les joignent. Ainsi le nom ou le téléphone d'un dossier modifié « suivent » sans écrire dans cette ligne, donc sans
/// changer sa version (regles-patients.md § 5, regles-medecins.md § 6).
/// </para>
/// <para>
/// Machine à états du <see cref="Statut"/> : <c>Planifie</c> → <c>Honore</c> | <c>Absent</c> | <c>Annule</c>, et retour à
/// <c>Planifie</c> seulement par la restauration (« Annuler » du toast, 5 minutes). Les règles qui permettent chaque
/// transition sont dans <c>ReglesRdv</c> ; les méthodes ci-dessous ne font que l'appliquer, une fois permise.
/// </para>
/// </summary>
public sealed class Rdv
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid PatientId { get; set; }

    public Guid MedecinId { get; set; }

    public DateTimeOffset Debut { get; set; }

    /// <summary>Début + durée de créneau du médecin au moment de la prise ; un RDV pris garde sa durée.</summary>
    public DateTimeOffset Fin { get; set; }

    public required string Motif { get; set; }

    public string? Precisions { get; set; }

    public StatutRdv Statut { get; set; } = StatutRdv.Planifie;

    public MotifAnnulation? MotifAnnulation { get; set; }

    public string? CommentaireAnnulation { get; set; }

    /// <summary>« Prévenir le patient par SMS » demandé à l'annulation : enregistré et journalisé (envoi : docs/finitions.md).</summary>
    public bool? PrevenirPatient { get; set; }

    /// <summary>Rappel par SMS la veille, demandé à la prise : enregistré et journalisé (envoi : docs/finitions.md).</summary>
    public bool RappelSms { get; set; }

    /// <summary>Nom de l'auteur de la prise, figé à cet instant.</summary>
    public required string CreePar { get; set; }

    public DateTimeOffset CreeLe { get; set; }

    /// <summary>Arrivée en salle d'attente. Ce n'est pas un statut : le RDV reste <c>Planifie</c>.</summary>
    public DateTimeOffset? ArriveLe { get; set; }

    /// <summary>Jeton de concurrence (colonne système <c>xmin</c> de PostgreSQL), pour If-Match / ETag.</summary>
    public uint Version { get; set; }

    public string VersionTexte => Version.ToString(CultureInfo.InvariantCulture);

    public void Deplacer(DateTimeOffset debut, DateTimeOffset fin)
    {
        Debut = debut;
        Fin = fin;
    }

    public void NoterArrivee(DateTimeOffset maintenant) => ArriveLe = maintenant;

    public void RetirerArrivee() => ArriveLe = null;

    /// <summary>Honoré ou Absent ; <c>arriveLe</c> n'est pas modifié.</summary>
    public void Terminer(StatutRdv statut)
    {
        if (statut is not (StatutRdv.Honore or StatutRdv.Absent))
            throw new ArgumentOutOfRangeException(nameof(statut), statut, "Seuls Honoré et Absent terminent un RDV.");
        Statut = statut;
    }

    public void Annuler(MotifAnnulation motif, string? commentaire, bool prevenirPatient)
    {
        Statut = StatutRdv.Annule;
        MotifAnnulation = motif;
        CommentaireAnnulation = commentaire;
        PrevenirPatient = prevenirPatient;
    }

    /// <summary>Remet l'état d'avant le dernier changement de statut (restauration).</summary>
    public void Restaurer(ChangementStatutRdv changement)
    {
        ArgumentNullException.ThrowIfNull(changement);
        Statut = changement.StatutAvant;
        MotifAnnulation = changement.MotifAnnulationAvant;
        CommentaireAnnulation = changement.CommentaireAnnulationAvant;
        if (Statut != StatutRdv.Annule) PrevenirPatient = null;
    }
}
