using System.Text.Json;
using CliniRdv.Api.Auth;
using CliniRdv.Api.Http;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Comptes;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CliniRdv.Api.Comptes;

/// <summary>
/// Gestion des comptes par l'Admin (docs/api/regles-comptes.md). Toutes les routes exigent la politique Admin.
/// Minces : forme de la requête, appel de <see cref="ServiceComptes"/>, traduction du résultat.
/// </summary>
public static class EndpointsComptes
{
    private const string CompteModifie = "Ce compte vient d’être modifié sur un autre poste.";

    public static IEndpointRouteBuilder MapperComptes(this IEndpointRouteBuilder app)
    {
        var comptes = app.MapGroup("/comptes").RequireAuthorization(Politiques.Admin);
        comptes.MapGet("", ListerAsync);
        comptes.MapGet("/{id}", LireAsync);
        comptes.MapPost("", CreerAsync);
        comptes.MapPatch("/{id}", ModifierAsync);
        comptes.MapPost("/{id}/reinitialisation", ReinitialiserAsync);
        return app;
    }

    /// <summary>GET /comptes → 200 CompteJson[] : actifs d'abord, puis Admin, Secrétaires, Médecins, puis nom (sans « Dr »).</summary>
    private static async Task<IResult> ListerAsync(ServiceComptes service, CancellationToken ct) =>
        TypedResults.Ok((await service.ListerAsync(ct)).Select(CompteJson.Depuis).ToList());

    /// <summary>GET /comptes/{id} → 200 CompteJson + ETag · 400 · 404.</summary>
    private static async Task<IResult> LireAsync(string id, HttpContext contexte, ServiceComptes service, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var compteId)) return IdInvalide();
        return await service.LireAsync(compteId, ct) is { } compte ? AvecEtag(contexte, compte) : Introuvable();
    }

    /// <summary>
    /// POST /comptes { nomComplet, email, role, medecinId? } → 201 { compte, motDePasseTemporaire } + ETag + Location.
    /// Ordre : 400 (corps, <c>errors</c> par champ) → 409 email-pris → 409 etat-incompatible (fiche).
    /// </summary>
    private static async Task<IResult> CreerAsync(HttpContext contexte, ServiceComptes service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        var medecinId = CorpsJson.LireTexte(corps, "medecinId");
        var saisie = ReglesComptes.Valider(new SaisieCompte(
            CorpsJson.LireTexte(corps, "nomComplet").Valeur,
            CorpsJson.LireTexte(corps, "email").Valeur,
            CorpsJson.LireTexte(corps, "role").Valeur,
            medecinId.Valeur,
            MedecinIdMalType: medecinId.Present && !medecinId.EstChaine));
        if (!saisie.Ok) return Problemes.SaisieInvalide(saisie.Erreurs, champ => ReglesComptes.LibellesChamps[champ]);

        return await service.CreerAsync(acteur, saisie.Donnees!, ct) switch
        {
            ResultatCreationCompte.Cree c => Cree(contexte, c),
            ResultatCreationCompte.EmailPris => Problemes.EmailPris(),
            ResultatCreationCompte.RattachementImpossible r => Problemes.RattachementImpossible(r.Message),
            _ => throw new InvalidOperationException("Résultat de création inattendu."),
        };
    }

    /// <summary>
    /// PATCH /comptes/{id} { role, medecinId? } | { actif }, <c>If-Match</c> → 200 CompteJson + ETag. Ordre : 400 (id,
    /// If-Match, corps) → 404 → 409 version-perimee → 409 compte-protege → 409 etat-incompatible (fiche).
    /// </summary>
    private static async Task<IResult> ModifierAsync(string id, HttpContext contexte, ServiceComptes service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var compteId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;
        var (corps, erreur) = await CorpsJson.LireObjetAsync(contexte.Request, ct);
        if (erreur is not null) return erreur;
        if (LireChangement(corps) is not { } changement)
            return Problemes.RequeteInvalide("Corps attendu : { role, medecinId? } (rôle Secretaire, Medecin ou Admin) ou { actif } (booléen).");

        return await service.ModifierAsync(acteur, compteId, version, changement, ct) switch
        {
            ResultatModificationCompte.Enregistre e => AvecEtag(contexte, e.Compte),
            ResultatModificationCompte.VersionPerimee => Problemes.VersionPerimee(CompteModifie),
            ResultatModificationCompte.Protege p => Problemes.CompteProtege(p.Raison),
            ResultatModificationCompte.RattachementImpossible r => Problemes.RattachementImpossible(r.Message),
            _ => Introuvable(),
        };
    }

    /// <summary>
    /// POST /comptes/{id}/reinitialisation (sans corps), <c>If-Match</c> → 200 { compte, motDePasseTemporaire } + ETag.
    /// Ordre : 400 (id, If-Match) → 404 → 409 version-perimee → 409 compte-protege (soi-meme-reinitialisation).
    /// </summary>
    private static async Task<IResult> ReinitialiserAsync(string id, HttpContext contexte, ServiceComptes service, CancellationToken ct)
    {
        if (!ActeurHttp.EssayerLire(contexte, out var acteur)) return Problemes.Resultat(Problemes.SessionExpiree());
        if (!Guid.TryParse(id, out var compteId)) return IdInvalide();
        if (!IfMatch.EssayerLire(contexte.Request, out var version, out var erreurVersion)) return erreurVersion!;

        return await service.ReinitialiserAsync(acteur, compteId, version, ct) switch
        {
            ResultatReinitialisation.Reinitialise r => AvecMotDePasse(contexte, r.Compte, r.MotDePasseTemporaire),
            ResultatReinitialisation.VersionPerimee => Problemes.VersionPerimee(CompteModifie),
            ResultatReinitialisation.Protege p => Problemes.CompteProtege(p.Raison),
            _ => Introuvable(),
        };
    }

    /* ------------------------------------------------------------------ */

    private static IResult IdInvalide() => Problemes.RequeteInvalide("Identifiant de compte invalide.");

    private static IResult Introuvable() => Problemes.Introuvable("Compte introuvable", "Ce compte n’existe pas.");

    private static Ok<CompteJson> AvecEtag(HttpContext contexte, Utilisateur compte)
    {
        IfMatch.PoserEtag(contexte, compte.Version);
        return TypedResults.Ok(CompteJson.Depuis(compte));
    }

    private static Ok<CompteEtMotDePasseJson> AvecMotDePasse(HttpContext contexte, Utilisateur compte, string motDePasse)
    {
        IfMatch.PoserEtag(contexte, compte.Version);
        return TypedResults.Ok(new CompteEtMotDePasseJson(CompteJson.Depuis(compte), motDePasse));
    }

    private static Created<CompteEtMotDePasseJson> Cree(HttpContext contexte, ResultatCreationCompte.Cree c)
    {
        IfMatch.PoserEtag(contexte, c.Compte.Version);
        return TypedResults.Created($"/comptes/{c.Compte.Id}", new CompteEtMotDePasseJson(CompteJson.Depuis(c.Compte), c.MotDePasseTemporaire));
    }

    /// <summary>
    /// Corps du PATCH : <c>{ role, medecinId? }</c> ou <c>{ actif }</c>, jamais les deux ni aucun (présence de la clé,
    /// même à <c>null</c>, comme <c>lireChangement</c> du BFF) ; sinon <c>null</c> (400).
    /// </summary>
    private static ChangementCompte? LireChangement(JsonElement corps)
    {
        var aRole = CorpsJson.Contient(corps, "role");
        if (aRole == CorpsJson.Contient(corps, "actif")) return null;
        if (!aRole) return CorpsJson.LireBooleen(corps, "actif") is { } actif ? new ChangementCompte.ChangerActif(actif) : null;

        if (!ReglesComptes.EssayerLireRole(CorpsJson.LireTexte(corps, "role").Valeur, out var role)) return null;
        var medecinId = CorpsJson.LireTexte(corps, "medecinId");
        if (medecinId.Present && !ReglesReprogrammation.IdentifiantValide(medecinId.Valeur)) return null;
        return new ChangementCompte.ChangerRole(role, medecinId.Valeur);
    }
}
