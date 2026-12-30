using CliniRdv.Api.Auth;
using CliniRdv.Api.Http;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Statistiques;

namespace CliniRdv.Api.Statistiques;

/// <summary>
/// Statistiques d'activité (docs/api/regles-statistiques.md), Admin uniquement. Les tableaux de bord de la Secrétaire et du
/// Médecin n'ont pas de statistiques propres : ils lisent <c>GET /rendez-vous</c> et <c>GET /medecins</c>, dans leur périmètre.
/// </summary>
public static class EndpointsStatistiques
{
    public static IEndpointRouteBuilder MapperStatistiques(this IEndpointRouteBuilder app)
    {
        app.MapGroup("/statistiques").RequireAuthorization(Politiques.Admin).MapGet("/activite", ActiviteAsync);
        return app;
    }

    /// <summary>
    /// GET /statistiques/activite?periode=jour|semaine|mois&amp;date=AAAA-MM-JJ, ou ?du=&amp;au= (31 jours au plus) → 200
    /// StatistiquesActiviteJson · 401 · 403 (avant tout 400) · 400 période, date, formes mêlées, plage.
    /// </summary>
    private static async Task<IResult> ActiviteAsync(HttpContext contexte, ServiceStatistiques service, CancellationToken ct)
    {
        var requete = contexte.Request.Query;
        var (plage, erreur) = ReglesStatistiques.LireDemande(requete.Premier("periode"), requete.Premier("date"),
            requete.Premier("du"), requete.Premier("au"));
        if (plage is null) return Problemes.RequeteInvalide(erreur!);
        return TypedResults.Ok(StatistiquesActiviteJson.Depuis(await service.ActiviteAsync(plage, ct)));
    }
}
