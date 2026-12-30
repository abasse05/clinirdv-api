using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.RendezVous;

namespace CliniRdv.Api.RendezVous;

// Formes JSON d'un rendez-vous (camelCase à la sérialisation), identiques aux types du front (lib/types.ts).
// Servent à l'historique d'un patient (lot 3) et aux routes des rendez-vous (lot 4).

/// <summary><c>PatientResume</c> : l'ordre des champs est celui du front.</summary>
public sealed record PatientResumeJson(Guid Id, string Nom, string Prenoms, string Telephone, Sexe Sexe, DateOnly DateNaissance)
{
    public static PatientResumeJson Depuis(Patient p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Id, p.Nom, p.Prenoms, p.Telephone, p.Sexe, p.DateNaissance);
    }

    public static PatientResumeJson Depuis(PatientResume p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Id, p.Nom, p.Prenoms, p.Telephone, p.Sexe, p.DateNaissance);
    }
}

/// <summary><c>MedecinResume</c>.</summary>
public sealed record MedecinResumeJson(Guid Id, string Nom, string Prenoms, string Specialite)
{
    public static MedecinResumeJson Depuis(MedecinResume m)
    {
        ArgumentNullException.ThrowIfNull(m);
        return new(m.Id, m.Nom, m.Prenoms, m.Specialite);
    }
}

/// <summary><c>RendezVous</c> du front. <c>version</c> : jeton de concurrence opaque, à renvoyer dans <c>If-Match</c>.</summary>
public sealed record RendezVousJson(
    Guid Id,
    PatientResumeJson Patient,
    MedecinResumeJson Medecin,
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
    string Version)
{
    public static RendezVousJson Depuis(RdvDuPatient r, PatientResumeJson patient)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Id, patient, MedecinResumeJson.Depuis(r.Medecin), r.Debut, r.Fin, r.Motif, r.Precisions, r.Statut,
            r.MotifAnnulation, r.CommentaireAnnulation, r.RappelSms, r.CreePar, r.CreeLe, r.ArriveLe, r.Version);
    }

    /// <summary>RDV lu par les routes des rendez-vous (patient et médecin joints).</summary>
    public static RendezVousJson Depuis(RdvLu lu)
    {
        ArgumentNullException.ThrowIfNull(lu);
        var r = lu.Rdv;
        return new(r.Id, PatientResumeJson.Depuis(lu.Patient), MedecinResumeJson.Depuis(lu.Medecin), r.Debut, r.Fin, r.Motif, r.Precisions,
            r.Statut, r.MotifAnnulation, r.CommentaireAnnulation, r.RappelSms, r.CreePar, r.CreeLe, r.ArriveLe, r.VersionTexte);
    }
}

/// <summary><c>Creneau</c> du front : créneaux d'un jour, ou proposés avec un 409 <c>creneau-pris</c> (<c>disponible</c> vrai).</summary>
public sealed record CreneauJson(DateTimeOffset Debut, DateTimeOffset Fin, bool Disponible)
{
    public static List<CreneauJson> Liste(IEnumerable<Creneau> creneaux) => [.. creneaux.Select(c => new CreneauJson(c.Debut, c.Fin, c.Disponible))];
}
