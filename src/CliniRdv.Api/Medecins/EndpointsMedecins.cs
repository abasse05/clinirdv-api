using System.Text.Json;
using CliniRdv.Api.Auth;
using CliniRdv.Api.Http;
using CliniRdv.Api.RendezVous;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Medecins;
using CliniRdv.Infrastructure.RendezVous;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CliniRdv.Api.Medecins;

/// <summary>
/// Routes des fiches médecins (docs/api/regles-medecins.md). Minces : forme de la requête (id, If-Match, corps,
/// validation par <see cref="ReglesMedecin"/>), appel de <see cref="ServiceMedecins"/>, traduction du résultat.
/// Les rôles sont vérifiés avant l'endpoint par les politiques (401/403 passent avant 400).
/// </summary>
public static class EndpointsMedecins
{
    private const string FicheModifiee = "Cette fiche vient d’être modifiée sur un autre poste.";

    public static IEndpointRouteBuilder MapperMedecins(this IEndpointRouteBuilder app)
    {
        var medecins = app.MapGroup("/medecins");
        medecins.MapGet("", ListerAsync);                // tous les rôles ; un Médecin ne voit que sa fiche
        medecins.MapGet("/{id}", LireAsync);
        medecins.MapPost("", CreerAsync).RequireAuthorization(Politiques.Admin);
        medecins.MapPatch("/{id}", ModifierAsync).RequireAuthorization(Politiques.Admin);
        medecins.MapGet("/{id}/a-reprogrammer", AReprogrammerAsync).RequireAuthorization(Politiques.SecretaireOuAdmin);
        medecins.MapGet("/{id}/creneaux", CreneauxAsync);  // tous les rôles ; un Médecin, sa seule fiche
        return app;
    }

    /// <summary>GET /medecins → 200 MedecinJson[] (actifs et inactifs, triés par nom puis prénoms) · 403 Médecin sans fiche.</summary>
    private static async Task<IResult> ListerAsync(HttpContext contexte, ServiceMedecins service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        return await service.ListerAsync(acteur, ct) switch
        {
            ResultatListeMedecins.Liste l => TypedResults.Ok(l.Medecins.Select(MedecinJson.Depuis).ToList()),
            _ => Problemes.HorsPerimetre(),
        };
    }

    /// <summary>GET /medecins/{id} → 200 MedecinJson + ETag · 400 id · 403 fiche d'un confrère · 404.</summary>
    private static async Task<IResult> LireAsync(string id, HttpContext contexte, ServiceMedecins service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var medecinId)) return IdInvalide();
        return await service.LireAsync(acteur, medecinId, ct) switch
        {
            ResultatLectureMedecin.Trouve t => AvecEtag(contexte, t.Fiche),
            ResultatLectureMedecin.AccesRefuse => Problemes.HorsPerimetre(),
            _ => Introuvable(),
        };
    }

    /// <summary>POST /medecins (Admin) → 201 MedecinJson + ETag + Location · 400 corps ou <c>errors</c> par champ.</summary>
    private static async Task<IResult> CreerAsync(HttpContext contexte, ServiceMedecins service, TimeProvider horloge, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        var saisie = ReglesMedecin.Valider(LireSaisie(corps), JourClinique.Jour(horloge.GetUtcNow()));
        if (!saisie.Ok) return SaisieInvalide(saisie);

        var fiche = await service.CreerAsync(acteur, saisie.Donnees!, ct);
        IfMatch.PoserEtag(contexte, fiche.Medecin.Version);
        return TypedResults.Created($"/medecins/{fiche.Medecin.Id}", MedecinJson.Depuis(fiche));
    }

    /// <summary>
    /// PATCH /medecins/{id} (Admin), fiche complète + <c>rdvConfirmes?</c>, <c>If-Match</c> → 200 MedecinJson + ETag.
    /// Ordre : 400 (id, If-Match, corps, rdvConfirmes, errors) → 404 → 409 version-perimee → 409 rdv-a-reprogrammer.
    /// </summary>
    private static async Task<IResult> ModifierAsync(string id, HttpContext contexte, ServiceMedecins service, TimeProvider horloge, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var medecinId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        if (LireRdvConfirmes(corps) is not { } confirmes)
            return Problemes.RequeteInvalide("« rdvConfirmes » doit être une liste d’identifiants de rendez-vous.");
        var saisie = ReglesMedecin.Valider(LireSaisie(corps), JourClinique.Jour(horloge.GetUtcNow()));
        if (!saisie.Ok) return SaisieInvalide(saisie);

        return await service.ModifierAsync(acteur, medecinId, version, saisie.Donnees!, confirmes, ct) switch
        {
            ResultatModificationMedecin.Enregistree e => AvecEtag(contexte, e.Fiche),
            ResultatModificationMedecin.VersionPerimee => Problemes.VersionPerimee(FicheModifiee),
            ResultatModificationMedecin.RdvAReprogrammer r => Problemes.RdvAReprogrammer(
                ReglesReprogrammation.Detail(r.RendezVous.Count, r.Desactivation), RdvAReprogrammerJson.Liste(r.RendezVous)),
            _ => Introuvable(),
        };
    }

    /// <summary>GET /medecins/{id}/a-reprogrammer (Secrétaire, Admin) → 200 RdvAReprogrammerJson[] triés par début · 400 · 404.</summary>
    private static async Task<IResult> AReprogrammerAsync(string id, ServiceMedecins service, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var medecinId)) return IdInvalide();
        return await service.AReprogrammerAsync(medecinId, ct) switch
        {
            ResultatAReprogrammer.Liste l => TypedResults.Ok(RdvAReprogrammerJson.Liste(l.RendezVous)),
            _ => Introuvable(),
        };
    }

    /// <summary>
    /// GET /medecins/{id}/creneaux?date=AAAA-MM-JJ → 200 CreneauJson[] (grille du jour, libres ou pris, passés compris).
    /// Ordre : 400 (id, date) → 403 fiche d'un confrère → 404 → 422 <c>creneau-invalide</c> raison <c>medecin-inactif</c>.
    /// </summary>
    private static async Task<IResult> CreneauxAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var medecinId)) return IdInvalide();
        if (!JourClinique.EssayerLireJourCalculable(contexte.Request.Query["date"].FirstOrDefault(), out var jour))
            return Problemes.RequeteInvalide("Le paramètre « date » est obligatoire, au format AAAA-MM-JJ.");
        return await service.CreneauxAsync(acteur, medecinId, jour, ct) switch
        {
            ResultatCreneaux.Liste l => TypedResults.Ok(CreneauJson.Liste(l.Creneaux)),
            ResultatCreneaux.AccesRefuse => Problemes.HorsPerimetre(),
            ResultatCreneaux.MedecinInactif => Problemes.CreneauInvalide(RaisonRefus.MedecinInactif),
            _ => Introuvable(),
        };
    }

    /* ------------------------------------------------------------------ */

    private static IResult IdInvalide() => Problemes.RequeteInvalide("Identifiant de médecin invalide.");

    private static IResult Introuvable() => Problemes.Introuvable("Médecin introuvable", "Cette fiche médecin n’existe pas.");

    private static IResult SaisieInvalide(ResultatMedecin saisie) =>
        Problemes.SaisieInvalide(saisie.Erreurs, champ => ReglesMedecin.Libelles[champ].ToLowerInvariant());

    private static Ok<MedecinJson> AvecEtag(HttpContext contexte, MedecinLu fiche)
    {
        IfMatch.PoserEtag(contexte, fiche.Medecin.Version);
        return TypedResults.Ok(MedecinJson.Depuis(fiche));
    }

    /// <summary>Corps → saisie brute : un champ mal typé devient <c>null</c>, et la règle répond avec le message du front.</summary>
    private static SaisieMedecin LireSaisie(JsonElement corps) => new(
        CorpsJson.LireTexte(corps, "nom").Valeur,
        CorpsJson.LireTexte(corps, "prenoms").Valeur,
        CorpsJson.LireTexte(corps, "specialite").Valeur,
        CorpsJson.LireEntier(corps, "dureeCreneau"),
        CorpsJson.LireBooleen(corps, "actif"),
        LirePlages(corps),
        CorpsJson.LireTexte(corps, "motifInactivite").Valeur,
        CorpsJson.LireTexteOuBrut(corps, "dateRetour"));

    private static List<PlageSaisie>? LirePlages(JsonElement corps)
    {
        if (CorpsJson.LireTableau(corps, "horaires") is not { } tableau) return null;
        return [.. tableau.EnumerateArray().Select(p => p.ValueKind == JsonValueKind.Object
            ? new PlageSaisie(CorpsJson.LireEntier(p, "jour"), CorpsJson.LireTexte(p, "debut").Valeur, CorpsJson.LireTexte(p, "fin").Valeur)
            : new PlageSaisie(null, null, null))];
    }

    /// <summary><c>rdvConfirmes</c> : absent ou <c>null</c> → [] ; liste d'au plus 500 identifiants ; autre chose → <c>null</c> (400).</summary>
    private static List<string>? LireRdvConfirmes(JsonElement corps)
    {
        if (!corps.TryGetProperty("rdvConfirmes", out var valeur) || valeur.ValueKind == JsonValueKind.Null) return [];
        if (valeur.ValueKind != JsonValueKind.Array || valeur.GetArrayLength() > ReglesReprogrammation.ConfirmesMax) return null;
        var ids = new List<string>();
        foreach (var element in valeur.EnumerateArray())
        {
            var texte = element.ValueKind == JsonValueKind.String ? element.GetString() : null;
            if (!ReglesReprogrammation.IdentifiantValide(texte)) return null;
            ids.Add(texte!);
        }
        return ids;
    }
}
