namespace CliniRdv.Domaine.RendezVous;

/// <summary>Motif d'annulation d'un RDV (<c>MOTIFS_ANNULATION</c> du front). Sérialisé en chaîne.</summary>
public enum MotifAnnulation
{
    DemandePatient,
    MedecinIndisponible,
    PatientHospitalise,
    ErreurSaisie,
    Autre,
}
