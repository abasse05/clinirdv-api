using System.Text.RegularExpressions;
using CliniRdv.Api.Auth;
using CliniRdv.Api.Http;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.RendezVous;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CliniRdv.Api.RendezVous;

/// <summary>
/// Routes des rendez-vous (docs/api/regles-rendez-vous.md). Minces : forme de la requête (paramètres, id, If-Match,
/// corps, validation par <see cref="ReglesSaisieRdv"/>), appel de <see cref="ServiceRendezVous"/>, traduction du résultat.
/// Mêmes contrôles, dans le même ordre et avec les mêmes messages que les routes BFF (<c>app/api/rendez-vous/**</c>) :
/// 401/403 (politiques) → 400 (id, If-Match, corps) → 404 → 403 périmètre → 409 version → 409 état → créneau.
/// </summary>
public static partial class EndpointsRendezVous
{
    private const int PlageMaxJours = 31;
    private const string RdvModifie = "Ce rendez-vous vient d’être modifié sur un autre poste.";

    public static IEndpointRouteBuilder MapperRendezVous(this IEndpointRouteBuilder app)
    {
        var rdv = app.MapGroup("/rendez-vous");
        // Tous les rôles (ROLES_STATUT du BFF) ; un Médecin, ses seuls RDV (périmètre vérifié par le service).
        rdv.MapGet("", ListerAsync);
        rdv.MapGet("/{id}", LireAsync);
        rdv.MapPost("/{id}/statut", ChangerStatutAsync);
        rdv.MapPost("/{id}/annulation", AnnulerAsync);
        rdv.MapPost("/{id}/restauration", RestaurerAsync);
        // Secrétaire et Admin (ROLES_PRISE_RDV, arrivée) : le Médecin reçoit 403 avant tout contrôle de forme.
        rdv.MapPost("", PrendreAsync).RequireAuthorization(Politiques.SecretaireOuAdmin);
        rdv.MapPatch("/{id}/creneau", ReprogrammerAsync).RequireAuthorization(Politiques.SecretaireOuAdmin);
        rdv.MapPost("/{id}/arrivee", NoterArriveeAsync).RequireAuthorization(Politiques.SecretaireOuAdmin);
        rdv.MapDelete("/{id}/arrivee", RetirerArriveeAsync).RequireAuthorization(Politiques.SecretaireOuAdmin);
        return app;
    }

    /// <summary>
    /// GET /rendez-vous?du=&amp;au=[&amp;medecinId=] → 200 RendezVousJson[] triés par début · 400 dates (absentes,
    /// invalides, du &gt; au, plus de 31 jours), medecinId · 403 Médecin : RDV d'un confrère ou compte sans fiche.
    /// </summary>
    private static async Task<IResult> ListerAsync(HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        var requete = contexte.Request.Query;
        if (!JourClinique.EssayerLireJourCalculable(requete["du"].FirstOrDefault(), out var du)
            || !JourClinique.EssayerLireJourCalculable(requete["au"].FirstOrDefault(), out var au))
            return Problemes.RequeteInvalide("Les paramètres « du » et « au » sont obligatoires, au format AAAA-MM-JJ.");
        var jours = au.DayNumber - du.DayNumber + 1;
        if (jours < 1) return Problemes.RequeteInvalide("La date « du » doit précéder ou égaler la date « au ».");
        if (jours > PlageMaxJours) return Problemes.RequeteInvalide($"La période demandée dépasse {PlageMaxJours} jours.");
        Guid? medecinId = null;
        if (requete.ContainsKey("medecinId"))
        {
            if (!EssayerLireId(requete["medecinId"].FirstOrDefault(), out var id)) return Problemes.RequeteInvalide("Identifiant de médecin invalide.");
            medecinId = id;
        }

        return await service.ListerAsync(acteur, du, au, medecinId, ct) switch
        {
            ResultatListeRdv.Liste l => TypedResults.Ok(l.RendezVous.Select(RendezVousJson.Depuis).ToList()),
            _ => Problemes.HorsPerimetre(),
        };
    }

    /// <summary>GET /rendez-vous/{id} → 200 RendezVousJson + ETag · 400 id · 404 · 403 RDV d'un confrère.</summary>
    private static async Task<IResult> LireAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!EssayerLireId(id, out var rdvId)) return IdInvalide();
        return await service.LireAsync(acteur, rdvId, ct) switch
        {
            ResultatLectureRdv.Trouve t => AvecEtag(contexte, t.Lu),
            ResultatLectureRdv.AccesRefuse => Problemes.HorsPerimetre(),
            _ => Introuvable(),
        };
    }

    /// <summary>
    /// POST /rendez-vous (Secrétaire, Admin), <c>CreerRendezVous</c> → 201 RendezVousJson + ETag + Location. Ordre : 400
    /// (corps, errors par champ, patient puis médecin inconnu) → 422 creneau-invalide → 409 creneau-pris → 409 patient-indisponible.
    /// </summary>
    private static async Task<IResult> PrendreAsync(HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        var (demande, erreurs) = ReglesSaisieRdv.LireDemande(champ => CorpsJson.LireValeur(corps, champ));
        if (demande is null) return Problemes.DemandeInvalide(erreurs);

        switch (await service.PrendreAsync(acteur, demande, ct))
        {
            case ResultatPrise.Cree c:
                IfMatch.PoserEtag(contexte, c.Lu.Rdv.Version);
                return TypedResults.Created($"/rendez-vous/{c.Lu.Rdv.Id}", RendezVousJson.Depuis(c.Lu));
            case ResultatPrise.PatientInconnu:
                return Problemes.DemandeInvalide([new("patientId", "Ce patient n’existe pas.")]);
            case ResultatPrise.MedecinInconnu:
                return Problemes.DemandeInvalide([new("medecinId", "Ce médecin n’existe pas.")]);
            case ResultatPrise.CreneauRefuse r:
                return TraduireCreneau(r.Refus);
            default:
                throw new InvalidOperationException("Résultat de prise de RDV inattendu.");
        }
    }

    /// <summary>
    /// PATCH /rendez-vous/{id}/creneau (Secrétaire, Admin), <c>{ debut }</c>, <c>If-Match</c> → 200 + ETag. Ordre : 400
    /// (id, If-Match, corps) → 404 → 409 version → 409 état → 422 (creneau-identique, puis règles de la prise) → 409.
    /// </summary>
    private static async Task<IResult> ReprogrammerAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!EssayerLireId(id, out var rdvId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        if (ReglesSaisieRdv.LireDebut(CorpsJson.LireValeur(corps, "debut")) is not { } debut)
            return Problemes.DemandeInvalide([new("debut", ReglesSaisieRdv.DebutInvalide)]);
        return Traduire(contexte, await service.ReprogrammerAsync(acteur, rdvId, version, debut, ct));
    }

    /// <summary>POST /rendez-vous/{id}/arrivee (Secrétaire, Admin), sans corps, <c>If-Match</c> → 200 + ETag.</summary>
    private static Task<IResult> NoterArriveeAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct) =>
        ArriveeAsync(id, contexte, service, arrivee: true, ct);

    /// <summary>DELETE /rendez-vous/{id}/arrivee (Secrétaire, Admin), sans corps, <c>If-Match</c> → 200 + ETag.</summary>
    private static Task<IResult> RetirerArriveeAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct) =>
        ArriveeAsync(id, contexte, service, arrivee: false, ct);

    private static async Task<IResult> ArriveeAsync(string id, HttpContext contexte, ServiceRendezVous service, bool arrivee, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!EssayerLireId(id, out var rdvId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        return Traduire(contexte, await service.ArriveeAsync(acteur, rdvId, version, arrivee, ct));
    }

    /// <summary>POST /rendez-vous/{id}/statut, <c>{ statut: "Honore" | "Absent" }</c>, <c>If-Match</c> → 200 + ETag.</summary>
    private static async Task<IResult> ChangerStatutAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!EssayerLireId(id, out var rdvId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        if (ReglesSaisieRdv.LireStatutCible(CorpsJson.LireValeur(corps, "statut")) is not { } statut)
            return Problemes.RequeteInvalide(ReglesSaisieRdv.StatutInvalide);
        return Traduire(contexte, await service.ChangerStatutAsync(acteur, rdvId, version, statut, ct));
    }

    /// <summary>POST /rendez-vous/{id}/annulation, <c>{ motif, commentaire?, prevenirPatient? }</c>, <c>If-Match</c> → 200 + ETag.</summary>
    private static async Task<IResult> AnnulerAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!EssayerLireId(id, out var rdvId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        var (demande, refus) = ReglesSaisieRdv.LireAnnulation(CorpsJson.LireValeur(corps, "motif"),
            CorpsJson.LireValeur(corps, "commentaire"), CorpsJson.LireValeur(corps, "prevenirPatient"));
        if (demande is null) return Problemes.RequeteInvalide(refus!);
        return Traduire(contexte, await service.AnnulerAsync(acteur, rdvId, version, demande, ct));
    }

    /// <summary>POST /rendez-vous/{id}/restauration, sans corps, <c>If-Match</c> (version renvoyée par le changement) → 200 + ETag.</summary>
    private static async Task<IResult> RestaurerAsync(string id, HttpContext contexte, ServiceRendezVous service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!EssayerLireId(id, out var rdvId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        return Traduire(contexte, await service.RestaurerAsync(acteur, rdvId, version, ct));
    }

    /* ------------------------------------------------------------------ */

    private static IResult Traduire(HttpContext contexte, ResultatModificationRdv resultat) => resultat switch
    {
        ResultatModificationRdv.Modifie m => AvecEtag(contexte, m.Lu),
        ResultatModificationRdv.AccesRefuse => Problemes.HorsPerimetre(),
        ResultatModificationRdv.VersionPerimee => Problemes.VersionPerimee(RdvModifie),
        ResultatModificationRdv.EtatIncompatible e => Problemes.Refus(e.Raison),
        ResultatModificationRdv.CreneauRefuse c => TraduireCreneau(c.Refus),
        _ => Introuvable(),
    };

    /// <summary>422 <c>creneau-invalide</c>, 409 <c>creneau-pris</c> (avec <c>creneauxProposes</c>) ou 409 <c>patient-indisponible</c>.</summary>
    public static IResult TraduireCreneau(RefusCreneau refus) => refus switch
    {
        RefusCreneau.Invalide i => Problemes.CreneauInvalide(i.Raison),
        RefusCreneau.Pris p => Problemes.CreneauPris(CreneauJson.Liste(p.Proposes)),
        _ => Problemes.PatientIndisponible(),
    };

    private static Ok<RendezVousJson> AvecEtag(HttpContext contexte, RdvLu lu)
    {
        IfMatch.PoserEtag(contexte, lu.Rdv.Version);
        return TypedResults.Ok(RendezVousJson.Depuis(lu));
    }

    private static IResult IdInvalide() => Problemes.RequeteInvalide("Identifiant de rendez-vous invalide.");

    private static IResult Introuvable() => Problemes.Introuvable("Rendez-vous introuvable", "Ce rendez-vous n’existe pas.");

    /// <summary>Identifiant de la forme acceptée par le BFF (<c>[A-Za-z0-9_-]{1,64}</c>) et qui est un GUID.</summary>
    private static bool EssayerLireId(string? valeur, out Guid id)
    {
        id = default;
        return valeur is not null && Identifiant().IsMatch(valeur) && Guid.TryParse(valeur, out id);
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,64}$")]
    private static partial Regex Identifiant();
}
