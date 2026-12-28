using System.Globalization;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Patients;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Textes d'un dossier patient pour le journal d'audit (lib/patients.ts et lib/server/patients.ts) : valeurs affichées,
/// différences avant / après, action, ligne « Doublon possible confirmé », libellé de l'entité. Mêmes chaînes que le front.
/// </summary>
public static class FormatPatient
{
    /// <summary>« P-00412 » : 5 chiffres au moins.</summary>
    public static string NumeroDossier(int numero) => $"P-{numero.ToString("D5", CultureInfo.InvariantCulture)}";

    /// <summary>Libellé de l'entité dans le journal : « Kouassi Aya · n° P-00412 » (<c>libelleAuditPatient</c>).</summary>
    public static string LibelleAudit(string nom, string prenoms, int numero) => $"{nom} {prenoms} · n° {NumeroDossier(numero)}";

    /// <summary><c>MOTIF_DOUBLON_LIBELLES</c>.</summary>
    public static string LibelleMotif(MotifDoublon motif) => motif switch
    {
        MotifDoublon.Telephone => "même téléphone",
        _ => "mêmes nom, prénoms et date de naissance",
    };

    /// <summary>Valeur affichée (<c>valeurAffichee</c>) : téléphone « +225 07 08 12 34 56 », date « 14/03/1981 ».</summary>
    public static string? Valeur(string champ, DonneesPatient d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return champ switch
        {
            "nom" => Vide(d.Nom),
            "prenoms" => Vide(d.Prenoms),
            "sexe" => d.Sexe.ToString(),
            "dateNaissance" => FormatMedecin.DateNumerique(d.DateNaissance),
            "telephone" => Telephones.Affiche(d.Telephone),
            "adresse" => Vide(d.Adresse),
            _ => throw new ArgumentOutOfRangeException(nameof(champ), champ, "Champ de dossier patient inconnu."),
        };
    }

    /// <summary>
    /// Champs modifiés (valeurs affichées avant / après) et inchangés, dans l'ordre du formulaire (<c>diffPatient</c>).
    /// Sans <paramref name="avant"/> (création) : chaque champ renseigné est un changement depuis <c>null</c>.
    /// </summary>
    public static (List<ChangementChamp> Changements, List<ChampInchange> Inchanges) Diff(DonneesPatient? avant, DonneesPatient apres)
    {
        ArgumentNullException.ThrowIfNull(apres);
        var changements = new List<ChangementChamp>();
        var inchanges = new List<ChampInchange>();
        foreach (var champ in ReglesPatients.Champs)
        {
            var libelle = ReglesPatients.Libelles[champ];
            var v1 = avant is null ? null : Valeur(champ, avant);
            var v2 = Valeur(champ, apres);
            if (v1 == v2)
            {
                if (avant is not null) inchanges.Add(new ChampInchange { Libelle = libelle, Valeur = v2 });
            }
            else
            {
                changements.Add(new ChangementChamp { Champ = champ, Libelle = libelle, Avant = v1, Apres = v2 });
            }
        }
        return (changements, inchanges);
    }

    /// <summary>« Création de patient », « Modification de patient », suivies de « malgré un doublon possible » si confirmé.</summary>
    public static string ActionAudit(bool creation, bool doublonConfirme) =>
        $"{(creation ? "Création" : "Modification")} de patient{(doublonConfirme ? " malgré un doublon possible" : "")}";

    /// <summary>
    /// Ligne « Doublon possible confirmé » : numéros de dossier et motifs,
    /// « P-00412 (mêmes nom, prénoms et date de naissance) ; P-00087 (même téléphone) ».
    /// </summary>
    public static ChangementChamp LigneDoublons(IEnumerable<Doublon> doublons) => new()
    {
        Champ = "doublonsConfirmes",
        Libelle = "Doublon possible confirmé",
        Avant = null,
        Apres = string.Join(" ; ", doublons.Select(d => $"{d.Patient.NumeroDossier} ({string.Join(", ", d.Motifs.Select(LibelleMotif))})")),
    };

    private static string? Vide(string? valeur) => string.IsNullOrEmpty(valeur) ? null : valeur;
}
