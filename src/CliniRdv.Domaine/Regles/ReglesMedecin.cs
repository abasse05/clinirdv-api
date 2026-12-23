using CliniRdv.Domaine.Medecins;

namespace CliniRdv.Domaine.Regles;

/// <summary>Erreur de saisie sur un champ (<c>errors.{champ}</c> d'un 400).</summary>
public sealed record ErreurChamp(string Champ, string Message);

/// <summary>
/// Fiche médecin telle que reçue, avant validation. Un champ vaut <c>null</c> s'il est absent ou mal typé (un nombre à
/// la place d'un texte…), ce qui donne le même message que côté front. <see cref="DateRetour"/> garde le texte JSON brut
/// d'une valeur qui n'est pas une chaîne, pour qu'elle soit refusée comme date invalide.
/// </summary>
public sealed record SaisieMedecin(
    string? Nom,
    string? Prenoms,
    string? Specialite,
    int? DureeCreneau,
    bool? Actif,
    IReadOnlyList<PlageSaisie>? Horaires,
    string? MotifInactivite,
    string? DateRetour);

/// <summary>Données validées, ou erreurs par champ dans l'ordre du front.</summary>
public sealed record ResultatMedecin(DonneesMedecin? Donnees, IReadOnlyList<ErreurChamp> Erreurs)
{
    public bool Ok => Donnees is not null;
}

/// <summary>
/// Validation d'une fiche médecin (lib/medecins.ts : <c>validerMedecin</c>, mêmes messages, même ordre des erreurs).
/// Nom sans « Dr », prénoms, spécialité, durée de créneau, horaires. Actif : au moins une plage, motif et date effacés.
/// Inactif : motif obligatoire, date de retour facultative et postérieure à aujourd'hui ; horaires gardés.
/// </summary>
public static class ReglesMedecin
{
    public const int NomMax = 80;
    public const int PrenomsMax = 120;
    public const int SpecialiteMax = 60;
    public const int MotifInactiviteMax = 60;

    /// <summary>Champs d'une fiche, dans l'ordre du formulaire et du journal (<c>CHAMPS_MEDECIN</c>).</summary>
    public static readonly IReadOnlyList<string> Champs = ["nom", "prenoms", "specialite", "dureeCreneau", "horaires", "actif", "motifInactivite", "dateRetour"];

    /// <summary>Libellés des champs (<c>CHAMP_MEDECIN_LIBELLES</c>).</summary>
    public static readonly IReadOnlyDictionary<string, string> Libelles = new Dictionary<string, string>
    {
        ["nom"] = "Nom",
        ["prenoms"] = "Prénoms",
        ["specialite"] = "Spécialité",
        ["dureeCreneau"] = "Durée de créneau",
        ["horaires"] = "Horaires",
        ["actif"] = "Statut",
        ["motifInactivite"] = "Motif d’inactivité",
        ["dateRetour"] = "Date de retour",
    };

    public static ResultatMedecin Valider(SaisieMedecin saisie, DateOnly aujourdhui)
    {
        ArgumentNullException.ThrowIfNull(saisie);
        var erreurs = new List<ErreurChamp>();
        void Erreur(string champ, string message) => erreurs.Add(new ErreurChamp(champ, message));

        var nom = TexteObligatoire(saisie.Nom is null ? null : Noms.SansDr(saisie.Nom), NomMax, "Le nom", nom: true);
        if (nom.Erreur is not null) Erreur("nom", nom.Erreur);
        var prenoms = TexteObligatoire(saisie.Prenoms, PrenomsMax, "Les prénoms", nom: true);
        if (prenoms.Erreur is not null) Erreur("prenoms", prenoms.Erreur);
        var specialite = TexteObligatoire(saisie.Specialite, SpecialiteMax, "La spécialité");
        if (specialite.Erreur is not null) Erreur("specialite", specialite.Erreur);

        var dureeValide = saisie.DureeCreneau is { } d && ReglesHoraires.DureesCreneau.Contains(d);
        if (!dureeValide) Erreur("dureeCreneau", $"Choisissez une durée parmi {string.Join(", ", ReglesHoraires.DureesCreneau)} minutes.");

        if (saisie.Actif is null) Erreur("actif", "Indiquez si le médecin est actif.");
        var actif = saisie.Actif == true;

        var horaires = ReglesHoraires.Valider(saisie.Horaires, dureeValide ? saisie.DureeCreneau!.Value : 0);
        if (!horaires.Ok) Erreur("horaires", horaires.Erreur!);
        else if (actif && horaires.Horaires!.Count == 0) Erreur("horaires", "Un médecin actif consulte au moins une demi-journée par semaine.");

        string? motifInactivite = null;
        DateOnly? dateRetour = null;
        if (saisie.Actif == false)
        {
            var motif = TexteObligatoire(saisie.MotifInactivite, MotifInactiviteMax, "Le motif");
            if (motif.Erreur is not null) Erreur("motifInactivite", motif.Erreur);
            else motifInactivite = motif.Texte;

            if (!string.IsNullOrEmpty(saisie.DateRetour))
            {
                if (!JourClinique.EssayerLireJourIso(saisie.DateRetour, out var jour)) Erreur("dateRetour", "Date invalide : utilisez le format jj/mm/aaaa.");
                else if (jour <= aujourdhui) Erreur("dateRetour", "La date de retour doit être postérieure à aujourd’hui.");
                else dateRetour = jour;
            }
        }

        if (erreurs.Count > 0) return new ResultatMedecin(null, erreurs);
        return new ResultatMedecin(
            new DonneesMedecin(nom.Texte!, prenoms.Texte!, specialite.Texte!, saisie.DureeCreneau!.Value, horaires.Horaires!,
                actif, motifInactivite, dateRetour),
            erreurs);
    }

    private static (string? Texte, string? Erreur) TexteObligatoire(string? valeur, int max, string libelle, bool nom = false)
    {
        var texte = valeur is null ? "" : Noms.NettoyerTexte(valeur);
        if (texte.Length == 0) return (null, $"{libelle} est obligatoire.");
        if (texte.Length > max) return (null, $"{max} caractères au plus.");
        if (nom && !Noms.EstNomValide(texte)) return (null, "Lettres, espaces, apostrophes et traits d’union uniquement.");
        return (texte, null);
    }
}
