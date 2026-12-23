using CliniRdv.Domaine.Medecins;

namespace CliniRdv.Infrastructure.Medecins;

/// <summary>Fiche lue, avec le compte rattaché éventuel (calculé par jointure : la liaison est portée par le compte).</summary>
public sealed record MedecinLu(Medecin Medecin, Guid? UtilisateurId);

public abstract record ResultatListeMedecins
{
    private ResultatListeMedecins() { }

    public sealed record Liste(IReadOnlyList<MedecinLu> Medecins) : ResultatListeMedecins;

    /// <summary>Compte Médecin sans fiche rattachée.</summary>
    public sealed record AccesRefuse : ResultatListeMedecins;
}

public abstract record ResultatLectureMedecin
{
    private ResultatLectureMedecin() { }

    public sealed record Trouve(MedecinLu Fiche) : ResultatLectureMedecin;

    /// <summary>Médecin qui demande la fiche d'un confrère, ou compte Médecin sans fiche.</summary>
    public sealed record AccesRefuse : ResultatLectureMedecin;

    public sealed record Introuvable : ResultatLectureMedecin;
}

public abstract record ResultatModificationMedecin
{
    private ResultatModificationMedecin() { }

    /// <summary>Fiche enregistrée (<paramref name="Modifiee"/> faux : rien n'avait changé, rien n'est journalisé).</summary>
    public sealed record Enregistree(MedecinLu Fiche, bool Modifiee) : ResultatModificationMedecin;

    public sealed record Introuvable : ResultatModificationMedecin;

    public sealed record VersionPerimee : ResultatModificationMedecin;

    /// <summary>Des RDV sortiraient des horaires : rien n'est enregistré, l'Admin doit confirmer (<c>rdvConfirmes</c>).</summary>
    public sealed record RdvAReprogrammer(IReadOnlyList<RdvPlanifie> RendezVous, bool Desactivation) : ResultatModificationMedecin;
}

public abstract record ResultatAReprogrammer
{
    private ResultatAReprogrammer() { }

    public sealed record Liste(IReadOnlyList<RdvPlanifie> RendezVous) : ResultatAReprogrammer;

    public sealed record Introuvable : ResultatAReprogrammer;
}
