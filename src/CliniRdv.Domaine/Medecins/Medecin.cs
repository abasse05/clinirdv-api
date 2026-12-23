using CliniRdv.Domaine.Regles;

namespace CliniRdv.Domaine.Medecins;

/// <summary>
/// Fiche médecin (docs/api/regles-medecins.md). Jamais supprimée : un médecin qui ne consulte plus devient inactif,
/// avec un motif. Le compte rattaché éventuel porte la liaison (<c>Utilisateur.MedecinId</c>) : la fiche ne contient
/// aucune donnée de compte.
/// </summary>
public sealed class Medecin
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Nom de famille, sans « Dr ».</summary>
    public required string Nom { get; set; }

    public required string Prenoms { get; set; }

    public required string Specialite { get; set; }

    /// <summary>Durée d'un créneau en minutes, parmi <see cref="ReglesHoraires.DureesCreneau"/>.</summary>
    public int DureeCreneau { get; set; }

    /// <summary>Plages de consultation, triées par jour puis par début. Gardées quand le médecin devient inactif.</summary>
    public List<PlageHoraire> Horaires { get; set; } = [];

    public bool Actif { get; set; } = true;

    /// <summary>Motif court (« En congé »), seulement si inactif.</summary>
    public string? MotifInactivite { get; set; }

    /// <summary>Date de retour prévue, facultative, seulement si inactif. Purement indicative.</summary>
    public DateOnly? DateRetour { get; set; }

    /// <summary>Jeton de concurrence (colonne système <c>xmin</c> de PostgreSQL), pour If-Match / ETag.</summary>
    public uint Version { get; set; }

    public DateTimeOffset CreeLe { get; set; }

    /// <summary>Données saisissables actuelles (comparaison avant / après pour le journal).</summary>
    public DonneesMedecin Donnees() => new(Nom, Prenoms, Specialite, DureeCreneau, Horaires,
        Actif, Actif ? null : MotifInactivite, Actif ? null : DateRetour);

    /// <summary>Remplace les données saisissables par des données validées.</summary>
    public void Appliquer(DonneesMedecin donnees)
    {
        ArgumentNullException.ThrowIfNull(donnees);
        Nom = donnees.Nom;
        Prenoms = donnees.Prenoms;
        Specialite = donnees.Specialite;
        DureeCreneau = donnees.DureeCreneau;
        Horaires = [.. donnees.Horaires];
        Actif = donnees.Actif;
        MotifInactivite = donnees.MotifInactivite;
        DateRetour = donnees.DateRetour;
    }

    public static Medecin Creer(DonneesMedecin donnees, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(donnees);
        var medecin = new Medecin { Nom = donnees.Nom, Prenoms = donnees.Prenoms, Specialite = donnees.Specialite, CreeLe = maintenant };
        medecin.Appliquer(donnees);
        return medecin;
    }
}
