namespace CliniRdv.Domaine.RendezVous;

/// <summary>Un créneau de la grille d'un médecin (<c>Creneau</c> du front) : libre ou pris.</summary>
public sealed record Creneau(DateTimeOffset Debut, DateTimeOffset Fin, bool Disponible);
