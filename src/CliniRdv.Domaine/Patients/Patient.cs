using System.Globalization;
using CliniRdv.Domaine.Regles;

namespace CliniRdv.Domaine.Patients;

/// <summary>
/// Dossier patient (docs/api/regles-patients.md). Jamais supprimé. Les repères de RDV (dernier, prochain) et
/// l'historique sont calculés à chaque lecture : aucun champ n'est écrit hors d'une édition du dossier, et la version
/// ne bouge que quand l'utilisateur modifie le dossier.
/// </summary>
public sealed class Patient
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Numéro attribué par la base (identité PostgreSQL) ; affiché « P-00412 » (<see cref="NumeroDossier"/>).</summary>
    public int Numero { get; set; }

    public required string Nom { get; set; }

    public required string Prenoms { get; set; }

    public Sexe Sexe { get; set; }

    public DateOnly DateNaissance { get; set; }

    /// <summary>E.164 : « +2250708123456 ».</summary>
    public required string Telephone { get; set; }

    public string? Adresse { get; set; }

    public DateTimeOffset CreeLe { get; set; }

    /// <summary>Nom de l'auteur de la création, figé à cet instant (comme <c>creePar</c> du front).</summary>
    public required string CreePar { get; set; }

    /// <summary>
    /// Forme de recherche : « kouassi aya » précédé d'une espace, pour que « début d'un mot » s'écrive
    /// <c>LIKE '% kou%'</c> (index trigramme). Recalculée à chaque édition, dans la même écriture.
    /// </summary>
    public string Recherche { get; private set; } = "";

    /// <summary>Clé des doublons d'identité : nom, prénoms normalisés et date de naissance (<c>identite</c> du front).</summary>
    public string CleIdentite { get; private set; } = "";

    /// <summary>Jeton de concurrence (colonne système <c>xmin</c> de PostgreSQL), pour If-Match / ETag.</summary>
    public uint Version { get; set; }

    /// <summary>« P-00412 » : 5 chiffres au moins.</summary>
    public string NumeroDossier => FormatPatient.NumeroDossier(Numero);

    public string VersionTexte => Version.ToString(CultureInfo.InvariantCulture);

    public DonneesPatient Donnees() => new(Nom, Prenoms, Sexe, DateNaissance, Telephone, Adresse);

    /// <summary>Remplace les champs saisis par des données validées et recalcule les formes de recherche.</summary>
    public void Appliquer(DonneesPatient donnees)
    {
        ArgumentNullException.ThrowIfNull(donnees);
        Nom = donnees.Nom;
        Prenoms = donnees.Prenoms;
        Sexe = donnees.Sexe;
        DateNaissance = donnees.DateNaissance;
        Telephone = donnees.Telephone;
        Adresse = donnees.Adresse;
        Recherche = ReglesPatients.FormeRecherche(Nom, Prenoms);
        CleIdentite = ReglesPatients.CleIdentite(Nom, Prenoms, DateNaissance);
    }

    public static Patient Creer(DonneesPatient donnees, string auteur, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(donnees);
        var patient = new Patient { Nom = donnees.Nom, Prenoms = donnees.Prenoms, Telephone = donnees.Telephone, CreePar = auteur, CreeLe = maintenant };
        patient.Appliquer(donnees);
        return patient;
    }
}
