using CliniRdv.Domaine.Patients;

namespace CliniRdv.Domaine.RendezVous;

/// <summary>Patient d'un RDV, tel qu'affiché (<c>PatientResume</c> du front) : ni adresse ni antécédents.</summary>
public sealed record PatientResume(Guid Id, string Nom, string Prenoms, string Telephone, Sexe Sexe, DateOnly DateNaissance);
