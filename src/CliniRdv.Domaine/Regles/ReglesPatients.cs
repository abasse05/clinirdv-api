using System.Globalization;
using System.Text.RegularExpressions;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Valeur d'un champ reçu dans un corps JSON : une chaîne (<see cref="Texte"/>), <c>null</c>, ou un autre type JSON
/// (<see cref="MalTypee"/> : nombre, booléen, objet…). La règle répond alors avec le même message que le front.
/// </summary>
public readonly record struct ValeurSaisie(string? Texte, bool MalTypee)
{
    public static ValeurSaisie Nulle => default;

    public static ValeurSaisie Autre => new(null, true);

    public static ValeurSaisie Chaine(string texte) => new(texte, false);
}

/// <summary>Un patient existant comparé à la saisie (doublons possibles). Ni adresse ni version.</summary>
public sealed record PatientExistant(Guid Id, int Numero, string Nom, string Prenoms, Sexe Sexe, DateOnly DateNaissance, string Telephone)
{
    public string NumeroDossier => FormatPatient.NumeroDossier(Numero);
}

/// <summary>Pourquoi un patient existant est signalé (<c>MOTIFS_DOUBLON</c> : « telephone », « identite »).</summary>
public enum MotifDoublon
{
    Telephone,
    Identite,
}

/// <summary>Doublon possible : le patient existant et ses motifs, les deux motifs dans l'ordre téléphone, identité.</summary>
public sealed record Doublon(PatientExistant Patient, IReadOnlyList<MotifDoublon> Motifs);

/// <summary>Repère d'une ligne de la liste des patients (<c>RepereRdv</c>).</summary>
public sealed record RepereRdv(Guid RendezVousId, DateTimeOffset Debut, StatutRdv Statut);

/// <summary>
/// Recherche instantanée analysée (<c>correspondRecherche</c> du front) : tous les patients, aucun, une suite de
/// chiffres du numéro local, ou des débuts de mots (forme normalisée, voir <see cref="Noms.NormaliserNom"/>).
/// </summary>
public abstract record RecherchePatient
{
    private RecherchePatient() { }

    public sealed record Tous : RecherchePatient;

    /// <summary>Recherche de chiffres sans aucun chiffre utile (« + », « 225 » seul après « + ») : aucun patient.</summary>
    public sealed record Aucun : RecherchePatient;

    public sealed record Chiffres(string Suite) : RecherchePatient;

    public sealed record Mots(IReadOnlyList<string> Debuts) : RecherchePatient;
}

/// <summary>
/// Règles pures des dossiers patients (lib/patients.ts, mêmes messages, même ordre des erreurs) : validation et
/// normalisation de la saisie, recherche, doublons possibles, repères de RDV, historique.
/// </summary>
public static partial class ReglesPatients
{
    public const int NomMax = 80;
    public const int PrenomsMax = 120;
    public const int AdresseMax = 200;
    public const int AgeMax = 120;
    public const int RechercheMax = 100;
    public const int DoublonsConfirmesMax = 20;

    /// <summary>Champs saisis, dans l'ordre du formulaire, des erreurs et du journal (<c>CHAMPS_PATIENT</c>).</summary>
    public static readonly IReadOnlyList<string> Champs = ["nom", "prenoms", "sexe", "dateNaissance", "telephone", "adresse"];

    /// <summary><c>CHAMP_PATIENT_LIBELLES</c>.</summary>
    public static readonly IReadOnlyDictionary<string, string> Libelles = new Dictionary<string, string>
    {
        ["nom"] = "Nom",
        ["prenoms"] = "Prénoms",
        ["sexe"] = "Sexe",
        ["dateNaissance"] = "Date de naissance",
        ["telephone"] = "Téléphone",
        ["adresse"] = "Adresse",
    };

    private const string DateInvalide = "Date invalide : utilisez le format jj/mm/aaaa, par exemple 14/03/1981.";

    /* ------------------------------------------------------------------ */
    /* Validation                                                          */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Dossier complet (corps de POST, <c>validerPatient</c>) : chaque champ est contrôlé, absent compris.
    /// <paramref name="saisie"/> : les champs présents dans le corps.
    /// </summary>
    public static (DonneesPatient? Donnees, IReadOnlyList<ErreurChamp> Erreurs) Valider(
        IReadOnlyDictionary<string, ValeurSaisie> saisie, DateOnly aujourdhui)
    {
        var (valeurs, erreurs) = ValiderChamps(saisie, aujourdhui, Champs);
        if (erreurs.Count > 0) return (null, erreurs);
        return (new DonneesPatient((string)valeurs["nom"]!, (string)valeurs["prenoms"]!, (Sexe)valeurs["sexe"]!,
            (DateOnly)valeurs["dateNaissance"]!, (string)valeurs["telephone"]!, (string?)valeurs["adresse"]), erreurs);
    }

    /// <summary>
    /// Corps de PATCH (<c>validerModification</c>) : seulement les champs présents, même à <c>null</c>
    /// (« nom »: null → « Le nom est obligatoire. »). Aucun champ connu : modification vide (la route répond 400).
    /// </summary>
    public static (ModificationPatient? Modification, IReadOnlyList<ErreurChamp> Erreurs) ValiderModification(
        IReadOnlyDictionary<string, ValeurSaisie> saisie, DateOnly aujourdhui)
    {
        ArgumentNullException.ThrowIfNull(saisie);
        var (v, erreurs) = ValiderChamps(saisie, aujourdhui, [.. Champs.Where(saisie.ContainsKey)]);
        if (erreurs.Count > 0) return (null, erreurs);
        return (new ModificationPatient(
            v.GetValueOrDefault("nom") as string,
            v.GetValueOrDefault("prenoms") as string,
            v.GetValueOrDefault("sexe") as Sexe?,
            v.GetValueOrDefault("dateNaissance") as DateOnly?,
            v.GetValueOrDefault("telephone") as string,
            v.ContainsKey("adresse"),
            v.GetValueOrDefault("adresse") as string), erreurs);
    }

    private static (Dictionary<string, object?> Valeurs, List<ErreurChamp> Erreurs) ValiderChamps(
        IReadOnlyDictionary<string, ValeurSaisie> saisie, DateOnly aujourdhui, IReadOnlyList<string> champs)
    {
        ArgumentNullException.ThrowIfNull(saisie);
        var valeurs = new Dictionary<string, object?>();
        var erreurs = new List<ErreurChamp>();
        foreach (var champ in champs)
        {
            var (valeur, erreur) = ValiderChamp(champ, saisie.GetValueOrDefault(champ), aujourdhui);
            if (erreur is null) valeurs[champ] = valeur;
            else erreurs.Add(new ErreurChamp(champ, erreur));
        }
        return (valeurs, erreurs);
    }

    private static (object? Valeur, string? Erreur) ValiderChamp(string champ, ValeurSaisie saisie, DateOnly aujourdhui)
    {
        var texte = saisie.Texte ?? "";
        switch (champ)
        {
            case "nom":
            {
                var v = Noms.NettoyerTexte(texte);
                return (v, ErreurNom(v, "Le nom est obligatoire.", NomMax));
            }
            case "prenoms":
            {
                var v = Noms.NettoyerTexte(texte);
                return (v, ErreurNom(v, "Les prénoms sont obligatoires.", PrenomsMax));
            }
            case "sexe":
                // Exactement « Femme » ou « Homme » : ni casse différente, ni valeur numérique (Enum.TryParse accepterait « 0 »).
                return texte switch
                {
                    "Femme" => (Sexe.Femme, null),
                    "Homme" => (Sexe.Homme, null),
                    _ => (null, "Choisissez Femme ou Homme."),
                };
            case "dateNaissance":
            {
                var erreur = ErreurDateNaissance(texte.Trim(), aujourdhui, out var jour);
                return (jour, erreur);
            }
            case "telephone":
            {
                var erreur = Telephones.Erreur(texte);
                return (erreur is null ? Telephones.VersE164(texte) : null, erreur);
            }
            case "adresse":
            {
                if (saisie.MalTypee) return (null, "Adresse invalide.");
                if (saisie.Texte is null) return (null, null);
                var v = Noms.NettoyerTexte(saisie.Texte);
                return v.Length > AdresseMax ? (null, $"{AdresseMax} caractères au plus.") : (v.Length == 0 ? null : v, null);
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(champ), champ, "Champ de dossier patient inconnu.");
        }
    }

    private static string? ErreurNom(string valeur, string obligatoire, int max)
    {
        if (valeur.Length == 0) return obligatoire;
        if (valeur.Length > max) return $"{max} caractères au plus.";
        if (!Noms.EstNomValide(valeur)) return "Lettres, espaces, apostrophes et traits d’union uniquement.";
        return null;
    }

    /// <summary>
    /// Date de naissance ISO (<c>erreurDateNaissance</c>) : date réelle (pas de 31/02), pas dans le futur (aujourd'hui
    /// accepté), au plus <see cref="AgeMax"/> ans révolus. Message d'erreur, ou <c>null</c> avec le jour lu.
    /// </summary>
    public static string? ErreurDateNaissance(string iso, DateOnly aujourdhui, out DateOnly jour)
    {
        jour = default;
        if (string.IsNullOrEmpty(iso)) return "La date de naissance est obligatoire.";
        if (!JourClinique.EssayerLireJourIso(iso, out jour)) return DateInvalide;
        if (jour > aujourdhui) return "La date de naissance ne peut pas être dans le futur.";
        if (Age(jour, aujourdhui) > AgeMax) return $"Vérifiez l’année : plus de {AgeMax} ans.";
        return null;
    }

    /// <summary>Âge en années révolues (<c>calculerAge</c>) : une année de moins avant l'anniversaire.</summary>
    public static int Age(DateOnly naissance, DateOnly auJour)
    {
        var age = auJour.Year - naissance.Year;
        if (auJour.Month < naissance.Month || (auJour.Month == naissance.Month && auJour.Day < naissance.Day)) age--;
        return age;
    }

    /* ------------------------------------------------------------------ */
    /* Formes normalisées (stockées, indexées)                             */
    /* ------------------------------------------------------------------ */

    /// <summary>« Kouassi », « Aya » → « kouassi aya » précédé d'une espace (colonne <c>recherche</c>).</summary>
    public static string FormeRecherche(string nom, string prenoms) => " " + Noms.NormaliserNom($"{nom} {prenoms}");

    /// <summary>« kouassi|aya|1981-03-14 » (colonne <c>cle_identite</c>, <c>identite</c> du front).</summary>
    public static string CleIdentite(string nom, string prenoms, DateOnly dateNaissance) =>
        $"{Noms.NormaliserNom(nom)}|{Noms.NormaliserNom(prenoms)}|{dateNaissance.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    /* ------------------------------------------------------------------ */
    /* Recherche                                                           */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Analyse de <c>q</c> (déjà limitée à 100 caractères par la route), comme <c>correspondRecherche</c> :
    /// <list type="bullet">
    /// <item>vide → tous ;</item>
    /// <item>chiffres seuls (espaces, « + », « . », « - » tolérés) → suite de chiffres du numéro local, l'indicatif 225
    ///   retiré s'il est précédé de « + » ou si la recherche dépasse 10 chiffres ;</item>
    /// <item>sinon → chaque mot normalisé doit commencer un mot du nom ou des prénoms.</item>
    /// </list>
    /// </summary>
    public static RecherchePatient AnalyserRecherche(string? recherche)
    {
        var q = (recherche ?? "").Trim();
        if (q.Length == 0) return new RecherchePatient.Tous();
        if (RechercheDeChiffres().IsMatch(q))
        {
            var chiffres = new string([.. q.Where(char.IsAsciiDigit)]);
            if (chiffres.Length == 0) return new RecherchePatient.Aucun();
            var suite = (q.StartsWith('+') || chiffres.Length > 10) && chiffres.StartsWith("225", StringComparison.Ordinal) ? chiffres[3..] : chiffres;
            return suite.Length == 0 ? new RecherchePatient.Aucun() : new RecherchePatient.Chiffres(suite);
        }
        var mots = Noms.NormaliserNom(q).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        // Rien d'utile après normalisation (« ' ») : tous les patients, comme `[].every(...)` côté front.
        return mots.Length == 0 ? new RecherchePatient.Tous() : new RecherchePatient.Mots(mots);
    }

    /* ------------------------------------------------------------------ */
    /* Doublons possibles                                                  */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Patients existants qui ressemblent au dossier (<c>detecterDoublons</c>) : même téléphone, ou mêmes nom, prénoms
    /// (normalisés) et date de naissance. <paramref name="exclure"/> : le patient modifié lui-même. Ordre : les deux
    /// motifs d'abord, puis nom, prénoms (français, sans accent ni casse) et numéro de dossier.
    /// </summary>
    public static IReadOnlyList<Doublon> DetecterDoublons(DonneesPatient dossier, IEnumerable<PatientExistant> existants, Guid? exclure = null)
    {
        ArgumentNullException.ThrowIfNull(dossier);
        ArgumentNullException.ThrowIfNull(existants);
        var telephone = Telephones.ChiffresSeuls(dossier.Telephone);
        var identite = CleIdentite(dossier.Nom, dossier.Prenoms, dossier.DateNaissance);
        var doublons = new List<Doublon>();
        foreach (var p in existants)
        {
            if (p.Id == exclure) continue;
            var motifs = new List<MotifDoublon>();
            if (Telephones.ChiffresSeuls(p.Telephone) == telephone) motifs.Add(MotifDoublon.Telephone);
            if (CleIdentite(p.Nom, p.Prenoms, p.DateNaissance) == identite) motifs.Add(MotifDoublon.Identite);
            if (motifs.Count > 0) doublons.Add(new Doublon(p, motifs));
        }
        return [.. doublons
            .OrderByDescending(d => d.Motifs.Count)
            .ThenBy(d => d.Patient.Nom, Noms.FrancaisBase)
            .ThenBy(d => d.Patient.Prenoms, Noms.FrancaisBase)
            .ThenBy(d => d.Patient.Numero)];
    }

    /// <summary>
    /// Contrôle des doublons à la modification (<c>doitControlerDoublons</c>) : seulement si le téléphone, le nom, les
    /// prénoms ou la date de naissance changent, à la normalisation près (« kouassi » → « Kouassi » ne compte pas).
    /// </summary>
    public static bool DoitControlerDoublons(DonneesPatient avant, DonneesPatient apres)
    {
        ArgumentNullException.ThrowIfNull(avant);
        ArgumentNullException.ThrowIfNull(apres);
        return Telephones.ChiffresSeuls(avant.Telephone) != Telephones.ChiffresSeuls(apres.Telephone)
            || CleIdentite(avant.Nom, avant.Prenoms, avant.DateNaissance) != CleIdentite(apres.Nom, apres.Prenoms, apres.DateNaissance);
    }

    /// <summary>
    /// Tous les doublons détectés ont-ils été vus et acceptés ? Un doublon apparu entre-temps redemande confirmation.
    /// Les identifiants sont comparés comme des GUID (casse indifférente).
    /// </summary>
    public static bool DoublonsConfirmes(IEnumerable<Doublon> detectes, IReadOnlyCollection<string> confirmes)
    {
        ArgumentNullException.ThrowIfNull(detectes);
        ArgumentNullException.ThrowIfNull(confirmes);
        var ids = confirmes.Select(c => Guid.TryParse(c, out var g) ? g : Guid.Empty).ToHashSet();
        return detectes.All(d => ids.Contains(d.Patient.Id));
    }

    /// <summary>Un identifiant de <c>doublonsConfirmes</c> bien formé (<c>lireDoublonsConfirmes</c>).</summary>
    public static bool IdentifiantConfirmeValide(string? valeur) => valeur is not null && Identifiant().IsMatch(valeur);

    /* ------------------------------------------------------------------ */
    /* Repères et historique                                               */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Repères d'une ligne de la liste (<c>reperesRdv</c>) :
    /// <list type="bullet">
    /// <item>dernier : le RDV commencé avant maintenant le plus récent, hors annulés ;</item>
    /// <item>prochain : le RDV planifié dont le début est à partir de maintenant, le plus proche.</item>
    /// </list>
    /// </summary>
    public static (RepereRdv? Dernier, RepereRdv? Prochain) Reperes(IEnumerable<RdvDuPatient> rdvs, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(rdvs);
        RdvDuPatient? dernier = null;
        RdvDuPatient? prochain = null;
        foreach (var r in rdvs)
        {
            if (r.Debut < maintenant)
            {
                if (r.Statut != StatutRdv.Annule && (dernier is null || r.Debut > dernier.Debut)) dernier = r;
            }
            else if (r.Statut == StatutRdv.Planifie && (prochain is null || r.Debut < prochain.Debut))
            {
                prochain = r;
            }
        }
        static RepereRdv? Repere(RdvDuPatient? r) => r is null ? null : new RepereRdv(r.Id, r.Debut, r.Statut);
        return (Repere(dernier), Repere(prochain));
    }

    /// <summary>Historique : du plus récent au plus ancien, puis par identifiant décroissant (magasin de démo).</summary>
    public static IReadOnlyList<RdvDuPatient> TrierHistorique(IEnumerable<RdvDuPatient> rdvs) =>
        [.. rdvs.OrderByDescending(r => r.Debut).ThenByDescending(r => r.Id.ToString(), StringComparer.Ordinal)];

    /// <summary>Dernière visite : le RDV honoré le plus récent commencé avant maintenant, ou <c>null</c>.</summary>
    public static RdvDuPatient? DerniereVisite(IEnumerable<RdvDuPatient> rdvs, DateTimeOffset maintenant) =>
        TrierHistorique(rdvs).FirstOrDefault(r => r.Statut == StatutRdv.Honore && r.Debut < maintenant);

    // Chiffres ASCII seulement ([0-9]), comme \d en JavaScript.
    [GeneratedRegex(@"^[0-9\s+.-]+$")]
    private static partial Regex RechercheDeChiffres();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex Identifiant();
}
