using CliniRdv.Api.Http;
using CliniRdv.Infrastructure.Persistance;

namespace CliniRdv.Api.Sante;

/// <summary>
/// Santé, sans clé du BFF ni jeton (sondes de Docker, Render, d'un superviseur) :
/// <c>/sante</c> dit seulement que le processus répond, sans toucher la base (Neon peut ainsi se mettre en veille) ;
/// <c>/sante/bd</c> vérifie aussi PostgreSQL.
/// </summary>
public static class EndpointsSante
{
    public static IEndpointRouteBuilder MapperSante(this IEndpointRouteBuilder app)
    {
        app.MapGet("/sante", () => TypedResults.Ok(new { statut = "ok" })).AllowAnonymous();
        app.MapGet("/sante/bd", async (CliniRdvDbContext db, CancellationToken ct) =>
            await db.Database.CanConnectAsync(ct)
                ? TypedResults.Ok(new { statut = "ok" })
                : Problemes.Resultat(Problemes.Creer(StatusCodes.Status503ServiceUnavailable, "Service indisponible", "La base de données ne répond pas.")))
            .AllowAnonymous();
        return app;
    }
}
