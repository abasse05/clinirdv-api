using System.Globalization;
using CliniRdv.Api.Auth;
using CliniRdv.Api.Http;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Audit;

namespace CliniRdv.Api.Audit;

/// <summary>
/// Lecture du journal d'audit (docs/api/regles-audit.md), Admin uniquement. Ajout seul : aucune route POST, PUT, PATCH ni
/// DELETE (405), même pour l'Admin.
/// </summary>
public static class EndpointsAudit
{
    public static IEndpointRouteBuilder MapperAudit(this IEndpointRouteBuilder app)
    {
        var audit = app.MapGroup("/audit").RequireAuthorization(Politiques.Admin);
        audit.MapGet("", ListerAsync);
        audit.MapGet("/{id}", LireAsync);
        return app;
    }

    /// <summary>
    /// GET /audit?page=1&amp;taille=20[&amp;utilisateur=][&amp;type=][&amp;du=&amp;au=] → 200 PageAuditJson, du plus récent au plus
    /// ancien · 401 · 403 · 400 (page ou taille, utilisateur, type, période, dans cet ordre).
    /// </summary>
    private static async Task<IResult> ListerAsync(HttpContext contexte, ServiceAudit service, CancellationToken ct)
    {
        var requete = contexte.Request.Query;
        if (Entier(requete.Premier("page"), 1, ReglesAudit.PageMax) is not { } page
            || Entier(requete.Premier("taille"), ReglesAudit.TailleDefaut, ReglesAudit.TailleMax) is not { } taille)
            return Problemes.RequeteInvalide($"« page » doit être un entier positif et « taille » un entier de 1 à {ReglesAudit.TailleMax}.");
        var (filtre, erreur) = ReglesAudit.LireFiltres(requete.Premier("utilisateur"), requete.Premier("type"),
            requete.Premier("du"), requete.Premier("au"));
        if (filtre is null) return Problemes.RequeteInvalide(erreur!);
        return TypedResults.Ok(PageAuditJson.Depuis(await service.ListerAsync(filtre, page, taille, ct)));
    }

    /// <summary>GET /audit/{id} → 200 EntreeAuditJson complète · 400 id · 404.</summary>
    private static async Task<IResult> LireAsync(string id, ServiceAudit service, CancellationToken ct)
    {
        if (!Guid.TryParse(id, out var entreeId)) return Problemes.RequeteInvalide("Identifiant d’entrée invalide.");
        return await service.LireAsync(entreeId, ct) is { } entree
            ? TypedResults.Ok(EntreeAuditJson.Depuis(entree))
            : Problemes.Introuvable("Entrée introuvable", "Cette entrée du journal n’existe pas.");
    }

    /// <summary>Entier de 1 à <paramref name="max"/>, quatre chiffres ASCII au plus (<c>lireEntier</c> du BFF) ; <c>null</c> s'il est invalide.</summary>
    private static int? Entier(string? brut, int defaut, int max)
    {
        if (brut is null) return defaut;
        if (brut.Length is 0 or > 4 || !brut.All(char.IsAsciiDigit)) return null;
        var n = int.Parse(brut, NumberStyles.None, CultureInfo.InvariantCulture);
        return n >= 1 && n <= max ? n : null;
    }
}
