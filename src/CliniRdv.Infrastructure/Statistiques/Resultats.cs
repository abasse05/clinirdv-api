using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Infrastructure.Statistiques;

/// <summary>RDV d'un médecin sur la période ; <paramref name="Annules"/> est compris dans <paramref name="Total"/>.</summary>
public sealed record ActiviteMedecin(MedecinResume Medecin, int Total, int Annules);

/// <summary>Médecin inactif au moment de la requête, et pourquoi.</summary>
public sealed record MedecinInactif(MedecinResume Medecin, string Motif);

/// <summary>Activité de la clinique sur une période (<c>StatistiquesActivite</c> du front) : des nombres, aucun patient.</summary>
public sealed record Activite(
    PlageJours Plage,
    int Total,
    IReadOnlyDictionary<StatutRdv, int> ParStatut,
    int ARenseigner,
    PlageJours PlagePrecedente,
    int TotalPrecedent,
    IReadOnlyList<TotalJour> ParJour,
    IReadOnlyList<TotalHeure>? ParHeure,
    IReadOnlyList<ActiviteMedecin> ParMedecin,
    int MedecinsActifs,
    int MedecinsTotal,
    IReadOnlyList<MedecinInactif> MedecinsInactifs,
    int NouveauxPatients);
