using CliniRdv.Api.RendezVous;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Patients;

namespace CliniRdv.Api.Patients;

// Formes JSON des dossiers patients (camelCase à la sérialisation), identiques aux types du front (lib/types.ts),
// champ pour champ et dans le même ordre.

/// <summary><c>Patient</c> du front. <c>version</c> : jeton de concurrence opaque, à renvoyer dans <c>If-Match</c>.</summary>
public sealed record PatientJson(
    Guid Id,
    string NumeroDossier,
    string Nom,
    string Prenoms,
    Sexe Sexe,
    DateOnly DateNaissance,
    string Telephone,
    string? Adresse,
    DateTimeOffset CreeLe,
    string CreePar,
    string Version)
{
    public static PatientJson Depuis(Patient p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new(p.Id, p.NumeroDossier, p.Nom, p.Prenoms, p.Sexe, p.DateNaissance, p.Telephone, p.Adresse, p.CreeLe, p.CreePar, p.VersionTexte);
    }
}

/// <summary><c>RepereRdv</c> : dernier ou prochain RDV d'une ligne de la liste.</summary>
public sealed record RepereRdvJson(Guid RendezVousId, DateTimeOffset Debut, StatutRdv Statut)
{
    public static RepereRdvJson? Depuis(RepereRdv? r) => r is null ? null : new(r.RendezVousId, r.Debut, r.Statut);
}

/// <summary><c>PatientListe</c> : le <c>Patient</c> complet, puis <c>dernierRdv</c> et <c>prochainRdv</c>.</summary>
public sealed record PatientListeJson(
    Guid Id,
    string NumeroDossier,
    string Nom,
    string Prenoms,
    Sexe Sexe,
    DateOnly DateNaissance,
    string Telephone,
    string? Adresse,
    DateTimeOffset CreeLe,
    string CreePar,
    string Version,
    RepereRdvJson? DernierRdv,
    RepereRdvJson? ProchainRdv)
{
    public static PatientListeJson Depuis(PatientListe ligne)
    {
        ArgumentNullException.ThrowIfNull(ligne);
        var p = ligne.Patient;
        return new(p.Id, p.NumeroDossier, p.Nom, p.Prenoms, p.Sexe, p.DateNaissance, p.Telephone, p.Adresse, p.CreeLe, p.CreePar, p.VersionTexte,
            RepereRdvJson.Depuis(ligne.DernierRdv), RepereRdvJson.Depuis(ligne.ProchainRdv));
    }
}

/// <summary><c>PagePatients</c> : <c>PageResult&lt;PatientListe&gt;</c> + <c>totalDossiers</c> + <c>nouveauxCeMois</c>.</summary>
public sealed record PagePatientsJson(IReadOnlyList<PatientListeJson> Items, int Total, int Page, int TaillePage, int TotalDossiers, int NouveauxCeMois)
{
    public static PagePatientsJson Depuis(PagePatients page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return new([.. page.Items.Select(PatientListeJson.Depuis)], page.Total, page.Page, page.TaillePage, page.TotalDossiers, page.NouveauxCeMois);
    }
}

/// <summary><c>DoublonPatient</c> (extension <c>doublons</c> d'un 409) : ni adresse ni version.</summary>
public sealed record DoublonJson(Guid Id, string NumeroDossier, string Nom, string Prenoms, Sexe Sexe, DateOnly DateNaissance, string Telephone,
    IReadOnlyList<string> Motifs)
{
    public static DoublonJson Depuis(Doublon d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var p = d.Patient;
        // Motifs en minuscules, comme MOTIFS_DOUBLON (« telephone », « identite ») : le convertisseur d'énumérations
        // global écrirait « Telephone ».
        return new(p.Id, p.NumeroDossier, p.Nom, p.Prenoms, p.Sexe, p.DateNaissance, p.Telephone,
            [.. d.Motifs.Select(m => m == MotifDoublon.Telephone ? "telephone" : "identite")]);
    }

    public static List<DoublonJson> Liste(IEnumerable<Doublon> doublons) => [.. doublons.Select(Depuis)];
}

/// <summary>Dernière visite : RDV honoré le plus récent commencé avant maintenant.</summary>
public sealed record DerniereVisiteJson(Guid RendezVousId, DateTimeOffset Debut, MedecinResumeJson Medecin);

/// <summary><c>HistoriquePatient</c>.</summary>
public sealed record HistoriqueJson(PatientResumeJson Patient, DerniereVisiteJson? DerniereVisite, IReadOnlyList<RendezVousJson> RendezVous)
{
    public static HistoriqueJson Depuis(HistoriquePatient h)
    {
        ArgumentNullException.ThrowIfNull(h);
        var patient = PatientResumeJson.Depuis(h.Patient);
        var visite = h.DerniereVisite is { } v ? new DerniereVisiteJson(v.Id, v.Debut, MedecinResumeJson.Depuis(v.Medecin)) : null;
        return new(patient, visite, [.. h.RendezVous.Select(r => RendezVousJson.Depuis(r, patient))]);
    }
}
