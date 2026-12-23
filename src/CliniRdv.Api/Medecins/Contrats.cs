using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Medecins;

namespace CliniRdv.Api.Medecins;

// Formes JSON des fiches médecins (camelCase à la sérialisation), identiques aux types du front (lib/types.ts).

/// <summary><c>PlageHoraire</c> : jour 1 (lundi) à 6 (samedi), heures « HH:mm ».</summary>
public sealed record PlageJson(int Jour, string Debut, string Fin);

/// <summary><c>Medecin</c> du front. <c>version</c> : jeton de concurrence opaque, à renvoyer dans <c>If-Match</c>.</summary>
public sealed record MedecinJson(
    Guid Id,
    string Nom,
    string Prenoms,
    string Specialite,
    bool Actif,
    string? MotifInactivite,
    DateOnly? DateRetour,
    int DureeCreneau,
    IReadOnlyList<PlageJson> Horaires,
    Guid? UtilisateurId,
    string Version)
{
    public static MedecinJson Depuis(MedecinLu fiche)
    {
        ArgumentNullException.ThrowIfNull(fiche);
        var m = fiche.Medecin;
        return new MedecinJson(m.Id, m.Nom, m.Prenoms, m.Specialite, m.Actif, m.MotifInactivite, m.DateRetour, m.DureeCreneau,
            [.. ReglesHoraires.Trier(m.Horaires).Select(p => new PlageJson(p.Jour, ReglesHoraires.Ecrire(p.Debut), ReglesHoraires.Ecrire(p.Fin)))],
            fiche.UtilisateurId, m.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}

public sealed record PatientRdvJson(Guid Id, string Nom, string Prenoms, string Telephone);

public sealed record MedecinRefJson(Guid Id);

/// <summary><c>RdvAReprogrammer</c> du front : de quoi rappeler le patient et ouvrir le RDV dans l'agenda.</summary>
public sealed record RdvAReprogrammerJson(Guid Id, DateTimeOffset Debut, DateTimeOffset Fin, string Motif, PatientRdvJson Patient, MedecinRefJson Medecin)
{
    public static RdvAReprogrammerJson Depuis(RdvPlanifie r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Id, r.Debut, r.Fin, r.Motif, new PatientRdvJson(r.Patient.Id, r.Patient.Nom, r.Patient.Prenoms, r.Patient.Telephone),
            new MedecinRefJson(r.MedecinId));
    }

    public static List<RdvAReprogrammerJson> Liste(IEnumerable<RdvPlanifie> rdvs) => [.. rdvs.Select(Depuis)];
}
