using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using CliniRdv.Api.Auth;
using CliniRdv.Api.Http;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Patients;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CliniRdv.Api.Patients;

/// <summary>
/// Routes des dossiers patients (docs/api/regles-patients.md). Minces : forme de la requête (paramètres, id, If-Match,
/// corps, validation par <see cref="ReglesPatients"/>), appel de <see cref="ServicePatients"/>, traduction du résultat.
/// Mêmes contrôles, dans le même ordre et avec les mêmes messages que les routes BFF (<c>app/api/patients/**</c>).
/// Les rôles sont vérifiés avant l'endpoint par les politiques (401/403 passent avant 400).
/// </summary>
public static partial class EndpointsPatients
{
    private const int TailleDefaut = 20;
    private const int TailleMax = 50;
    private const int PageMax = 100_000;
    private const string DossierModifie = "Ce dossier vient d’être modifié sur un autre poste.";

    public static IEndpointRouteBuilder MapperPatients(this IEndpointRouteBuilder app)
    {
        var patients = app.MapGroup("/patients");
        patients.MapGet("", ListerAsync);                     // tous les rôles ; un Médecin, ses seuls patients
        patients.MapGet("/{id}", LireAsync);
        patients.MapGet("/{id}/historique", HistoriqueAsync);
        // Le Médecin consulte seulement : 403 avant tout contrôle de forme.
        patients.MapPost("", CreerAsync).RequireAuthorization(Politiques.SecretaireOuAdmin);
        patients.MapPatch("/{id}", ModifierAsync).RequireAuthorization(Politiques.SecretaireOuAdmin);
        return app;
    }

    /// <summary>
    /// GET /patients?q=&amp;page=1&amp;taille=20 → 200 PagePatientsJson · 400 q (plus de 100 caractères), page, taille
    /// · 403 Médecin sans fiche. Une page au-delà du total renvoie 200 avec <c>items</c> vide.
    /// </summary>
    private static async Task<IResult> ListerAsync(HttpContext contexte, ServicePatients service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        var requete = contexte.Request.Query;
        var q = (requete["q"].FirstOrDefault() ?? "").Trim();
        if (q.Length > ReglesPatients.RechercheMax)
            return Problemes.RequeteInvalide($"La recherche dépasse {ReglesPatients.RechercheMax} caractères.");
        if (Entier(requete["page"].FirstOrDefault(), 1, 1, PageMax, Entier6()) is not { } page)
            return Problemes.RequeteInvalide("« page » doit être un entier à partir de 1.");
        if (Entier(requete["taille"].FirstOrDefault(), TailleDefaut, 1, TailleMax, Entier6()) is not { } taille)
            return TailleInvalide();

        return await service.ListerAsync(acteur, q, page, taille, ct) switch
        {
            ResultatListePatients.Page p => TypedResults.Ok(PagePatientsJson.Depuis(p.Contenu)),
            _ => Problemes.HorsPerimetre(),
        };
    }

    /// <summary>GET /patients/{id} → 200 PatientJson + ETag · 400 id · 404 · 403 patient hors du périmètre du médecin.</summary>
    private static async Task<IResult> LireAsync(string id, HttpContext contexte, ServicePatients service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var patientId)) return IdInvalide();
        return await service.LireAsync(acteur, patientId, ct) switch
        {
            ResultatLecturePatient.Trouve t => AvecEtag(contexte, t.Patient),
            ResultatLecturePatient.AccesRefuse => Problemes.HorsPerimetre(),
            _ => Introuvable(),
        };
    }

    /// <summary>GET /patients/{id}/historique?taille=20 → 200 HistoriqueJson. Ordre : 400 (id, taille) → 404 → 403.</summary>
    private static async Task<IResult> HistoriqueAsync(string id, HttpContext contexte, ServicePatients service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var patientId)) return IdInvalide();
        if (Entier(contexte.Request.Query["taille"].FirstOrDefault(), TailleDefaut, 1, TailleMax, Entier2()) is not { } taille)
            return TailleInvalide();
        return await service.HistoriqueAsync(acteur, patientId, taille, ct) switch
        {
            ResultatHistoriquePatient.Trouve t => TypedResults.Ok(HistoriqueJson.Depuis(t.Historique)),
            ResultatHistoriquePatient.AccesRefuse => Problemes.HorsPerimetre(),
            _ => Introuvable(),
        };
    }

    /// <summary>
    /// POST /patients (Secrétaire, Admin), <c>CreerPatient</c> → 201 PatientJson + ETag + Location.
    /// Ordre : 400 (corps, doublonsConfirmes, errors) → 409 doublon-possible (sauf si tous confirmés).
    /// </summary>
    private static async Task<IResult> CreerAsync(HttpContext contexte, ServicePatients service, TimeProvider horloge, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        if (LireDoublonsConfirmes(corps) is not { } confirmes) return DoublonsConfirmesInvalides();
        var (donnees, erreurs) = ReglesPatients.Valider(LireSaisie(corps), JourClinique.Jour(horloge.GetUtcNow()));
        if (donnees is null) return SaisieInvalide(erreurs);

        switch (await service.CreerAsync(acteur, donnees, confirmes, ct))
        {
            case ResultatCreationPatient.Cree c:
                IfMatch.PoserEtag(contexte, c.Patient.Version);
                return TypedResults.Created($"/patients/{c.Patient.Id}", PatientJson.Depuis(c.Patient));
            case ResultatCreationPatient.DoublonPossible d:
                return Problemes.DoublonPossible(d.Doublons.Count, DoublonJson.Liste(d.Doublons));
            default:
                throw new InvalidOperationException("Résultat de création inattendu.");
        }
    }

    /// <summary>
    /// PATCH /patients/{id} (Secrétaire, Admin), champs modifiés + <c>doublonsConfirmes?</c>, <c>If-Match</c> → 200
    /// PatientJson + ETag. Ordre : 400 (id, If-Match, corps, doublonsConfirmes, errors, aucun champ) → 404 → 409
    /// version-perimee → 409 doublon-possible.
    /// </summary>
    private static async Task<IResult> ModifierAsync(string id, HttpContext contexte, ServicePatients service, TimeProvider horloge, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var patientId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        if (LireDoublonsConfirmes(corps) is not { } confirmes) return DoublonsConfirmesInvalides();
        var (modification, erreurs) = ReglesPatients.ValiderModification(LireSaisie(corps), JourClinique.Jour(horloge.GetUtcNow()));
        if (modification is null) return SaisieInvalide(erreurs);
        if (modification.EstVide)
            return Problemes.RequeteInvalide("Aucun champ à modifier : nom, prenoms, sexe, dateNaissance, telephone ou adresse.");

        return await service.ModifierAsync(acteur, patientId, version, modification, confirmes, ct) switch
        {
            ResultatModificationPatient.Enregistre e => AvecEtag(contexte, e.Patient),
            ResultatModificationPatient.VersionPerimee => Problemes.VersionPerimee(DossierModifie),
            ResultatModificationPatient.DoublonPossible d => Problemes.DoublonPossible(d.Doublons.Count, DoublonJson.Liste(d.Doublons)),
            _ => Introuvable(),
        };
    }

    /* ------------------------------------------------------------------ */

    private static IResult IdInvalide() => Problemes.RequeteInvalide("Identifiant de patient invalide.");

    private static IResult TailleInvalide() => Problemes.RequeteInvalide($"« taille » doit être un entier de 1 à {TailleMax}.");

    private static IResult DoublonsConfirmesInvalides() =>
        Problemes.RequeteInvalide("« doublonsConfirmes » doit être une liste d’identifiants de patients.");

    private static IResult Introuvable() => Problemes.Introuvable("Patient introuvable", "Ce patient n’existe pas.");

    private static IResult SaisieInvalide(IEnumerable<ErreurChamp> erreurs) =>
        Problemes.SaisieInvalide(erreurs, champ => ReglesPatients.Libelles[champ].ToLowerInvariant());

    private static Ok<PatientJson> AvecEtag(HttpContext contexte, Patient patient)
    {
        IfMatch.PoserEtag(contexte, patient.Version);
        return TypedResults.Ok(PatientJson.Depuis(patient));
    }

    /// <summary>
    /// Entier de <paramref name="min"/> à <paramref name="max"/> lu dans l'URL (<paramref name="defaut"/> s'il est
    /// absent), ou <c>null</c> s'il est invalide : vide, signe, espace, trop de chiffres (<c>entier</c> du BFF).
    /// </summary>
    private static int? Entier(string? brut, int defaut, int min, int max, Regex forme)
    {
        if (brut is null) return defaut;
        if (!forme.IsMatch(brut)) return null;
        var n = int.Parse(brut, NumberStyles.None, CultureInfo.InvariantCulture);
        return n >= min && n <= max ? n : null;
    }

    /// <summary>Champs connus présents dans le corps : chaîne, <c>null</c>, ou autre type JSON (refusé par la règle).</summary>
    private static Dictionary<string, ValeurSaisie> LireSaisie(JsonElement corps)
    {
        var saisie = new Dictionary<string, ValeurSaisie>();
        foreach (var champ in ReglesPatients.Champs)
        {
            if (!corps.TryGetProperty(champ, out var valeur)) continue;
            saisie[champ] = valeur.ValueKind switch
            {
                JsonValueKind.String => ValeurSaisie.Chaine(valeur.GetString()!),
                JsonValueKind.Null => ValeurSaisie.Nulle,
                _ => ValeurSaisie.Autre,
            };
        }
        return saisie;
    }

    /// <summary><c>doublonsConfirmes</c> : absent ou <c>null</c> → [] ; liste d'au plus 20 identifiants ; autre chose → <c>null</c> (400).</summary>
    private static List<string>? LireDoublonsConfirmes(JsonElement corps)
    {
        if (!corps.TryGetProperty("doublonsConfirmes", out var valeur) || valeur.ValueKind == JsonValueKind.Null) return [];
        if (valeur.ValueKind != JsonValueKind.Array || valeur.GetArrayLength() > ReglesPatients.DoublonsConfirmesMax) return null;
        var ids = new List<string>();
        foreach (var element in valeur.EnumerateArray())
        {
            var texte = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
            if (!ReglesPatients.IdentifiantConfirmeValide(texte)) return null;
            ids.Add(texte!);
        }
        return ids;
    }

    // Chiffres ASCII seulement, comme /^\d{1,6}$/ en JavaScript.
    [GeneratedRegex("^[0-9]{1,6}$")]
    private static partial Regex Entier6();

    [GeneratedRegex("^[0-9]{1,2}$")]
    private static partial Regex Entier2();
}
