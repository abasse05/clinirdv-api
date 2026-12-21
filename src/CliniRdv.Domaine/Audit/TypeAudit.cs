namespace CliniRdv.Domaine.Audit;

/// <summary>Type d'une entrée du journal (<c>TYPES_AUDIT</c> du front).</summary>
public enum TypeAudit
{
    Connexion,
    ConnexionRefusee,
    Creation,
    Modification,
    Annulation,
    Compte,
    Conflit,
}

/// <summary>Type de l'entité concernée par une entrée du journal.</summary>
public enum TypeEntite
{
    Patient,
    RendezVous,
    Medecin,
    Utilisateur,
    Session,
}
