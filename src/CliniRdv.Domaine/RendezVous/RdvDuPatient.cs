namespace CliniRdv.Domaine.RendezVous;

/// <summary>Médecin d'un RDV, tel qu'affiché (<c>MedecinResume</c> du front).</summary>
public sealed record MedecinResume(Guid Id, string Nom, string Prenoms, string Specialite);

/// <summary>
/// Un RDV d'un patient, tel que le lisent la liste des patients (repères) et l'historique : la forme <c>RendezVous</c>
/// du front, sans le patient (c'est celui du dossier). Fourni par <c>ISourceRendezVousPatient</c> (Infrastructure),
/// qui sera branché sur la table des RDV au lot Rendez-vous.
/// </summary>
public sealed record RdvDuPatient(
    Guid Id,
    Guid PatientId,
    MedecinResume Medecin,
    DateTimeOffset Debut,
    DateTimeOffset Fin,
    string Motif,
    string? Precisions,
    StatutRdv Statut,
    MotifAnnulation? MotifAnnulation,
    string? CommentaireAnnulation,
    bool RappelSms,
    string CreePar,
    DateTimeOffset CreeLe,
    DateTimeOffset? ArriveLe,
    string Version);
