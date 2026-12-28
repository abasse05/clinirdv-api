using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Infrastructure.Patients;

/// <summary>Ligne de la liste : le dossier et ses repères (calculés sur les RDV du périmètre de l'appelant).</summary>
public sealed record PatientListe(Patient Patient, RepereRdv? DernierRdv, RepereRdv? ProchainRdv);

/// <summary>Page de la liste (<c>PagePatients</c>) : <c>Total</c> = recherche ; les deux derniers chiffres = tout le périmètre.</summary>
public sealed record PagePatients(IReadOnlyList<PatientListe> Items, int Total, int Page, int TaillePage, int TotalDossiers, int NouveauxCeMois);

/// <summary>Historique d'un dossier : RDV triés et limités, dernière visite dans le périmètre de l'appelant.</summary>
public sealed record HistoriquePatient(Patient Patient, RdvDuPatient? DerniereVisite, IReadOnlyList<RdvDuPatient> RendezVous);

public abstract record ResultatListePatients
{
    private ResultatListePatients() { }

    public sealed record Page(PagePatients Contenu) : ResultatListePatients;

    /// <summary>Compte Médecin rattaché à aucune fiche.</summary>
    public sealed record AccesRefuse : ResultatListePatients;
}

public abstract record ResultatLecturePatient
{
    private ResultatLecturePatient() { }

    public sealed record Trouve(Patient Patient) : ResultatLecturePatient;

    public sealed record Introuvable : ResultatLecturePatient;

    /// <summary>Médecin sans RDV avec ce patient, ou compte Médecin sans fiche.</summary>
    public sealed record AccesRefuse : ResultatLecturePatient;
}

public abstract record ResultatHistoriquePatient
{
    private ResultatHistoriquePatient() { }

    public sealed record Trouve(HistoriquePatient Historique) : ResultatHistoriquePatient;

    public sealed record Introuvable : ResultatHistoriquePatient;

    public sealed record AccesRefuse : ResultatHistoriquePatient;
}

public abstract record ResultatCreationPatient
{
    private ResultatCreationPatient() { }

    public sealed record Cree(Patient Patient) : ResultatCreationPatient;

    /// <summary>Des patients existants ressemblent à la saisie et n'ont pas tous été confirmés : rien n'est enregistré.</summary>
    public sealed record DoublonPossible(IReadOnlyList<Doublon> Doublons) : ResultatCreationPatient;
}

public abstract record ResultatModificationPatient
{
    private ResultatModificationPatient() { }

    /// <summary>Dossier enregistré (<paramref name="Modifie"/> faux : rien n'avait changé, rien n'est journalisé).</summary>
    public sealed record Enregistre(Patient Patient, bool Modifie) : ResultatModificationPatient;

    public sealed record Introuvable : ResultatModificationPatient;

    public sealed record VersionPerimee : ResultatModificationPatient;

    public sealed record DoublonPossible(IReadOnlyList<Doublon> Doublons) : ResultatModificationPatient;
}
