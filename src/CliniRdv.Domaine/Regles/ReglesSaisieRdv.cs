using System.Globalization;
using System.Text.RegularExpressions;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Regles;

/// <summary>Prise de RDV validée (<c>CreerRendezVous</c>) : motif nettoyé, précisions <c>null</c> si vides.</summary>
public sealed record DemandeRdv(Guid PatientId, Guid MedecinId, DateTimeOffset Debut, string Motif, string? Precisions, bool RappelSms);

/// <summary>Annulation validée (<c>AnnulerRendezVous</c>) : commentaire <c>null</c> si vide.</summary>
public sealed record DemandeAnnulation(MotifAnnulation Motif, string? Commentaire, bool PrevenirPatient);

/// <summary>
/// Validation des corps des routes de RDV, mêmes contrôles, même ordre et mêmes messages que les routes BFF :
/// <c>lireDemandeRdv</c> et <c>lireDemandeReprogrammation</c> (lib/prise-rdv.ts), <c>lireDemande</c> de la route
/// d'annulation et le contrôle du statut demandé. Les identifiants de l'API sont des GUID : un identifiant d'une autre
/// forme est « manquant ou invalide ».
/// </summary>
public static partial class ReglesSaisieRdv
{
    public const int MotifMax = 120;
    public const int PrecisionsMax = 250;
    public const int CommentaireAnnulationMax = 250;

    public const string DebutInvalide = "Début manquant ou invalide (instant ISO 8601 en UTC).";
    public const string MotifAnnulationInvalide = "Le motif d’annulation est obligatoire et doit faire partie de la liste.";
    public const string StatutInvalide = "« statut » doit valoir « Honore » ou « Absent ». Une annulation passe par /annulation.";

    private static readonly string[] FormatsInstant =
    [
        "yyyy-MM-dd'T'HH:mm'Z'", "yyyy-MM-dd'T'HH:mm:ss'Z'",
        "yyyy-MM-dd'T'HH:mm:ss.f'Z'", "yyyy-MM-dd'T'HH:mm:ss.ff'Z'", "yyyy-MM-dd'T'HH:mm:ss.fff'Z'",
    ];

    /// <summary>
    /// Instant ISO 8601 en UTC qui existe au calendrier : « 2026-12-08T10:00:00Z » (secondes et millièmes facultatifs),
    /// comme <c>estInstantIso</c>. Rien d'autre : ni décalage horaire, ni espace, ni 30 février.
    /// </summary>
    public static bool EssayerLireInstant(string? valeur, out DateTimeOffset instant)
    {
        instant = default;
        return valeur is not null
            && Instant().IsMatch(valeur)
            && DateTimeOffset.TryParseExact(valeur, FormatsInstant, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out instant);
    }

    /// <summary>Espaces de début et de fin retirés, espaces multiples réduits (<c>nettoyer</c>).</summary>
    public static string Nettoyer(string valeur)
    {
        ArgumentNullException.ThrowIfNull(valeur);
        return Espaces().Replace(valeur, " ").Trim();
    }

    /// <summary>Motif : obligatoire, 120 caractères au plus après nettoyage (<c>erreurMotif</c>).</summary>
    public static string? ErreurMotif(string motif)
    {
        var texte = Nettoyer(motif);
        if (texte.Length == 0) return "Indiquez le motif du rendez-vous.";
        if (texte.Length > MotifMax) return $"Le motif ne doit pas dépasser {MotifMax} caractères.";
        return null;
    }

    /// <summary>Précisions : facultatives, 250 caractères au plus (<c>erreurPrecisions</c>).</summary>
    public static string? ErreurPrecisions(string precisions)
    {
        ArgumentNullException.ThrowIfNull(precisions);
        return precisions.Trim().Length > PrecisionsMax ? $"Les précisions ne doivent pas dépasser {PrecisionsMax} caractères." : null;
    }

    /// <summary>
    /// Corps de POST /rendez-vous (<c>lireDemandeRdv</c>). Les erreurs, une par champ, sont dans l'ordre :
    /// patientId, medecinId, debut, motif, precisions, rappelSms. <paramref name="champ"/> donne la valeur d'un champ.
    /// </summary>
    public static (DemandeRdv? Demande, IReadOnlyList<ErreurChamp> Erreurs) LireDemande(Func<string, ValeurJson> champ)
    {
        ArgumentNullException.ThrowIfNull(champ);
        var erreurs = new List<ErreurChamp>();
        var patientId = LireId(champ("patientId"));
        if (patientId is null) erreurs.Add(new("patientId", "Patient manquant ou invalide."));
        var medecinId = LireId(champ("medecinId"));
        if (medecinId is null) erreurs.Add(new("medecinId", "Médecin manquant ou invalide."));
        var debutBrut = champ("debut");
        DateTimeOffset debut = default;
        if (!debutBrut.EstTexte || !EssayerLireInstant(debutBrut.Texte, out debut)) erreurs.Add(new("debut", DebutInvalide));

        var motif = champ("motif");
        var erreurMotif = motif.EstTexte ? ErreurMotif(motif.Texte!) : "Indiquez le motif du rendez-vous.";
        if (erreurMotif is not null) erreurs.Add(new("motif", erreurMotif));

        var precisions = champ("precisions");
        if (precisions.Genre is not (GenreValeur.Absente or GenreValeur.Nulle or GenreValeur.Texte))
            erreurs.Add(new("precisions", "Les précisions doivent être un texte."));
        var textePrecisions = precisions.EstTexte ? precisions.Texte! : "";
        if (ErreurPrecisions(textePrecisions) is { } erreurPrecisions) erreurs.Add(new("precisions", erreurPrecisions));

        var rappel = champ("rappelSms");
        if (rappel.Genre is not (GenreValeur.Absente or GenreValeur.Booleen))
            erreurs.Add(new("rappelSms", "« rappelSms » doit valoir true ou false."));

        if (erreurs.Count > 0) return (null, erreurs);
        var precisionsNettes = textePrecisions.Trim();
        return (new DemandeRdv(patientId!.Value, medecinId!.Value, debut, Nettoyer(motif.Texte!),
            precisionsNettes.Length == 0 ? null : precisionsNettes, rappel.Genre == GenreValeur.Booleen && rappel.Booleen), []);
    }

    /// <summary>Corps de PATCH /rendez-vous/{id}/creneau : <c>{ debut }</c> en instant ISO UTC, ou <c>null</c> (400).</summary>
    public static DateTimeOffset? LireDebut(ValeurJson debut) =>
        debut.EstTexte && EssayerLireInstant(debut.Texte, out var instant) ? instant : null;

    /// <summary>Corps de POST /rendez-vous/{id}/statut : <c>Honore</c> ou <c>Absent</c>, casse comprise ; sinon <c>null</c> (400).</summary>
    public static StatutRdv? LireStatutCible(ValeurJson statut) => statut.Texte switch
    {
        _ when !statut.EstTexte => null,
        "Honore" => StatutRdv.Honore,
        "Absent" => StatutRdv.Absent,
        _ => null,
    };

    /// <summary>
    /// Corps de POST /rendez-vous/{id}/annulation : motif de la liste (obligatoire), commentaire facultatif (texte de 250
    /// caractères au plus après <c>trim</c>, vide → <c>null</c>), <c>prevenirPatient</c> booléen (absent → faux).
    /// Renvoie la demande, ou le message du premier refus.
    /// </summary>
    public static (DemandeAnnulation? Demande, string? Erreur) LireAnnulation(ValeurJson motif, ValeurJson commentaire, ValeurJson prevenirPatient)
    {
        if (!motif.EstTexte || !Enum.GetNames<MotifAnnulation>().Contains(motif.Texte, StringComparer.Ordinal))
            return (null, MotifAnnulationInvalide);
        if (commentaire.Genre is not (GenreValeur.Absente or GenreValeur.Nulle or GenreValeur.Texte))
            return (null, "Le commentaire doit être un texte.");
        var texte = commentaire.EstTexte ? commentaire.Texte!.Trim() : "";
        if (texte.Length > CommentaireAnnulationMax)
            return (null, $"Le commentaire ne doit pas dépasser {CommentaireAnnulationMax} caractères.");
        if (prevenirPatient.Genre is not (GenreValeur.Absente or GenreValeur.Booleen))
            return (null, "« prevenirPatient » doit valoir true ou false.");
        return (new DemandeAnnulation(Enum.Parse<MotifAnnulation>(motif.Texte!), texte.Length == 0 ? null : texte,
            prevenirPatient.Genre == GenreValeur.Booleen && prevenirPatient.Booleen), null);
    }

    /// <summary>Identifiant reçu : une chaîne de la forme <c>[A-Za-z0-9_-]{1,64}</c>, qui est un GUID ; sinon <c>null</c>.</summary>
    private static Guid? LireId(ValeurJson valeur) =>
        valeur.EstTexte && Identifiant().IsMatch(valeur.Texte!) && Guid.TryParse(valeur.Texte, out var id) ? id : null;

    // Chiffres ASCII seulement, comme \d en JavaScript.
    [GeneratedRegex(@"^[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}(:[0-9]{2}(\.[0-9]{1,3})?)?Z$")]
    private static partial Regex Instant();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Espaces();

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex Identifiant();
}
