using Microsoft.AspNetCore.Diagnostics;

namespace CliniRdv.Api.Http;

/// <summary>
/// Gestionnaire d'exceptions (IExceptionHandler, appelé par <c>UseExceptionHandler</c>) : jamais de page HTML ni de
/// trace de pile. Requête mal formée → 400 (413 si trop volumineuse) ; tout le reste → 500 générique, journalisé.
/// </summary>
public sealed partial class GestionnaireExceptions(ILogger<GestionnaireExceptions> journal) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        var probleme = exception switch
        {
            BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
                Problemes.Creer(StatusCodes.Status413PayloadTooLarge, "Requête trop volumineuse", "Le corps de la requête dépasse la taille permise."),
            BadHttpRequestException => Problemes.Creer(StatusCodes.Status400BadRequest, "Requête invalide", "La requête est mal formée."),
            _ => null,
        };
        if (probleme is null)
        {
            ErreurInattendue(journal, exception);
            probleme = Problemes.Creer(StatusCodes.Status500InternalServerError, "Erreur interne", "Une erreur inattendue est survenue. Réessayez plus tard.");
        }
        await Problemes.EcrireAsync(httpContext, probleme);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Erreur inattendue pendant le traitement de la requête.")]
    private static partial void ErreurInattendue(ILogger journal, Exception exception);
}
