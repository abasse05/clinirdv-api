namespace CliniRdv.Domaine.RendezVous;

/// <summary>Statut d'un rendez-vous (<c>STATUTS_RDV</c> du front). Sérialisé en chaîne, sans accent.</summary>
public enum StatutRdv
{
    Planifie,
    Honore,
    Annule,
    Absent,
}
