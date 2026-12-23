namespace CliniRdv.Domaine.Medecins;

/// <summary>
/// Données saisissables d'une fiche médecin, déjà validées (<c>ReglesMedecin.Valider</c>) : nom sans « Dr »,
/// horaires triés, motif et date de retour à <c>null</c> pour un médecin actif (<c>DonneesMedecin</c> du front).
/// </summary>
public sealed record DonneesMedecin(
    string Nom,
    string Prenoms,
    string Specialite,
    int DureeCreneau,
    IReadOnlyList<PlageHoraire> Horaires,
    bool Actif,
    string? MotifInactivite,
    DateOnly? DateRetour);
