using CliniRdv.Api.RendezVous;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Statistiques;

namespace CliniRdv.Api.Statistiques;

// Forme JSON de StatistiquesActivite (lib/types.ts), champ pour champ et dans le même ordre.

public sealed record PeriodePrecedenteJson(DateOnly Du, DateOnly Au, int Total);

public sealed record TotalJourJson(DateOnly Jour, int Total);

public sealed record TotalHeureJson(string Heure, int Total);

public sealed record ActiviteMedecinJson(MedecinResumeJson Medecin, int Total, int Annules);

public sealed record MedecinInactifJson(MedecinResumeJson Medecin, string Motif);

public sealed record MedecinsActifsJson(int Actifs, int Total, IReadOnlyList<MedecinInactifJson> Inactifs);

/// <summary><c>StatistiquesActivite</c>. <c>parStatut</c> : les quatre clés, telles quelles (« Planifie »), toujours présentes.</summary>
public sealed record StatistiquesActiviteJson(
    DateOnly Du,
    DateOnly Au,
    int Total,
    IReadOnlyDictionary<StatutRdv, int> ParStatut,
    int ARenseigner,
    PeriodePrecedenteJson PeriodePrecedente,
    IReadOnlyList<TotalJourJson> ParJour,
    IReadOnlyList<TotalHeureJson>? ParHeure,
    IReadOnlyList<ActiviteMedecinJson> ParMedecin,
    MedecinsActifsJson Medecins,
    int NouveauxPatients)
{
    public static StatistiquesActiviteJson Depuis(Activite a)
    {
        ArgumentNullException.ThrowIfNull(a);
        return new(a.Plage.Du, a.Plage.Au, a.Total, a.ParStatut, a.ARenseigner,
            new(a.PlagePrecedente.Du, a.PlagePrecedente.Au, a.TotalPrecedent),
            [.. a.ParJour.Select(j => new TotalJourJson(j.Jour, j.Total))],
            a.ParHeure is null ? null : [.. a.ParHeure.Select(h => new TotalHeureJson(h.Heure, h.Total))],
            [.. a.ParMedecin.Select(m => new ActiviteMedecinJson(MedecinResumeJson.Depuis(m.Medecin), m.Total, m.Annules))],
            new(a.MedecinsActifs, a.MedecinsTotal,
                [.. a.MedecinsInactifs.Select(m => new MedecinInactifJson(MedecinResumeJson.Depuis(m.Medecin), m.Motif))]),
            a.NouveauxPatients);
    }
}
