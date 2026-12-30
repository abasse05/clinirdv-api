namespace CliniRdv.Domaine.RendezVous;

/// <summary>
/// Dernier changement de statut d'un RDV (Honoré, Absent, Annulé), mémorisé pour la restauration (regles-rendez-vous.md
/// § 10) : auteur, instant, état d'avant et version du RDV juste après le changement. Une ligne au plus par RDV,
/// oubliée (supprimée) par la restauration.
/// <para>
/// Elle vit dans sa propre table, et non dans la ligne du RDV : <see cref="VersionApres"/> est le <c>xmin</c> obtenu par
/// le changement, et l'écrire dans la même ligne changerait aussitôt ce <c>xmin</c>.
/// </para>
/// </summary>
public sealed class ChangementStatutRdv
{
    public Guid RendezVousId { get; set; }

    public Guid AuteurId { get; set; }

    public DateTimeOffset FaitLe { get; set; }

    public StatutRdv StatutAvant { get; set; }

    public MotifAnnulation? MotifAnnulationAvant { get; set; }

    public string? CommentaireAnnulationAvant { get; set; }

    public uint VersionApres { get; set; }

    /// <summary>État d'avant <paramref name="rdv"/>, avant qu'il change.</summary>
    public static ChangementStatutRdv Avant(Rdv rdv, Guid auteurId, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        return new ChangementStatutRdv
        {
            RendezVousId = rdv.Id,
            AuteurId = auteurId,
            FaitLe = maintenant,
            StatutAvant = rdv.Statut,
            MotifAnnulationAvant = rdv.MotifAnnulation,
            CommentaireAnnulationAvant = rdv.CommentaireAnnulation,
        };
    }
}
