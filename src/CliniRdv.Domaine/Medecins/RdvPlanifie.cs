using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Medecins;

/// <summary>Coordonnées du patient d'un RDV à reprogrammer (pour le rappeler), jamais dans un log ni un <c>detail</c>.</summary>
public sealed record PatientContact(Guid Id, string Nom, string Prenoms, string Telephone);

/// <summary>
/// Ce que les règles de reprogrammation lisent d'un rendez-vous (<c>RdvControle</c> de lib/medecins.ts). Fourni par
/// <c>ISourceRendezVousMedecin</c> (Infrastructure), qui sera branché sur la table des RDV au lot Rendez-vous.
/// </summary>
public sealed record RdvPlanifie(
    Guid Id,
    Guid MedecinId,
    DateTimeOffset Debut,
    DateTimeOffset Fin,
    string Motif,
    StatutRdv Statut,
    PatientContact Patient);
