using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Infrastructure.RendezVous;

/// <summary>RDV lu avec le patient et le médecin (joints, jamais recopiés : voir <see cref="Rdv"/>).</summary>
public sealed record RdvLu(Rdv Rdv, PatientResume Patient, MedecinResume Medecin);

/// <summary>Pourquoi le créneau demandé (prise, reprogrammation) est refusé.</summary>
public abstract record RefusCreneau
{
    private RefusCreneau() { }

    /// <summary>422 <c>creneau-invalide</c> avec sa raison.</summary>
    public sealed record Invalide(RaisonRefus Raison) : RefusCreneau;

    /// <summary>409 <c>creneau-pris</c> avec les prochains créneaux libres du même médecin (le conflit est journalisé).</summary>
    public sealed record Pris(IReadOnlyList<Creneau> Proposes) : RefusCreneau;

    /// <summary>409 <c>patient-indisponible</c>.</summary>
    public sealed record PatientIndisponible : RefusCreneau;
}

public abstract record ResultatListeRdv
{
    private ResultatListeRdv() { }

    public sealed record Liste(IReadOnlyList<RdvLu> RendezVous) : ResultatListeRdv;

    /// <summary>Médecin qui demande les RDV d'un confrère, ou compte Médecin sans fiche.</summary>
    public sealed record AccesRefuse : ResultatListeRdv;
}

public abstract record ResultatLectureRdv
{
    private ResultatLectureRdv() { }

    public sealed record Trouve(RdvLu Lu) : ResultatLectureRdv;

    public sealed record Introuvable : ResultatLectureRdv;

    public sealed record AccesRefuse : ResultatLectureRdv;
}

public abstract record ResultatPrise
{
    private ResultatPrise() { }

    public sealed record Cree(RdvLu Lu) : ResultatPrise;

    /// <summary>400 <c>errors.patientId</c> : « Ce patient n’existe pas. »</summary>
    public sealed record PatientInconnu : ResultatPrise;

    /// <summary>400 <c>errors.medecinId</c> : « Ce médecin n’existe pas. »</summary>
    public sealed record MedecinInconnu : ResultatPrise;

    public sealed record CreneauRefuse(RefusCreneau Refus) : ResultatPrise;
}

/// <summary>
/// Résultat d'une modification d'un RDV existant (arrivée, statut, annulation, restauration, reprogrammation), dans
/// l'ordre des contrôles : 404 → 403 périmètre → 409 version → 409 état → (créneau) → succès.
/// </summary>
public abstract record ResultatModificationRdv
{
    private ResultatModificationRdv() { }

    public sealed record Modifie(RdvLu Lu) : ResultatModificationRdv;

    public sealed record Introuvable : ResultatModificationRdv;

    public sealed record AccesRefuse : ResultatModificationRdv;

    public sealed record VersionPerimee : ResultatModificationRdv;

    /// <summary>409 <c>etat-incompatible</c> avec sa raison.</summary>
    public sealed record EtatIncompatible(RaisonRefus Raison) : ResultatModificationRdv;

    public sealed record CreneauRefuse(RefusCreneau Refus) : ResultatModificationRdv;
}

public abstract record ResultatCreneaux
{
    private ResultatCreneaux() { }

    public sealed record Liste(IReadOnlyList<Creneau> Creneaux) : ResultatCreneaux;

    public sealed record Introuvable : ResultatCreneaux;

    public sealed record AccesRefuse : ResultatCreneaux;

    /// <summary>422 <c>creneau-invalide</c>, raison <c>medecin-inactif</c>.</summary>
    public sealed record MedecinInactif : ResultatCreneaux;
}
