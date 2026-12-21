using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using CliniRdv.Domaine.Regles;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace CliniRdv.Api.Http;

/// <summary>Limite par IP sur la connexion, tous e-mails confondus (section <c>LimiteIp</c>, regles-auth.md § 3).</summary>
public sealed class OptionsLimiteIp
{
    public const string Section = "LimiteIp";

    [Range(1, 100_000)]
    public int Requetes { get; set; } = 30;

    [Range(1, 86_400)]
    public int FenetreSecondes { get; set; } = 300;
}

/// <summary>Noms des politiques du RateLimiter.</summary>
public static class PolitiquesLimite
{
    public const string ConnexionParIp = "connexion-par-ip";
}

/// <summary>Conventions HTTP communes à toutes les routes : JSON, ProblemDetails, exceptions, limite par IP, clé du BFF.</summary>
public static class ConventionsHttp
{
    private const string TitreErreur500ParDefaut = "An error occurred while processing your request.";

    private static readonly Dictionary<int, (string Titre, string Detail)> TitresFrancais = new()
    {
        [400] = ("Requête invalide", "La requête est mal formée."),
        [401] = ("Session expirée", "Votre session a expiré. Reconnectez-vous pour continuer."),
        [403] = ("Accès refusé", "Vous n’avez pas accès à cet élément."),
        [404] = ("Introuvable", "La ressource demandée n’existe pas."),
        [405] = ("Méthode non autorisée", "Cette méthode n’est pas permise sur cette ressource."),
        [413] = ("Requête trop volumineuse", "Le corps de la requête dépasse la taille permise."),
        [415] = ("Type de contenu non pris en charge", "Le corps de la requête doit être du JSON."),
        [429] = ("Trop de tentatives", "Trop de requêtes. Réessayez plus tard."),
        [500] = ("Erreur interne", "Une erreur inattendue est survenue. Réessayez plus tard."),
        [503] = ("Service indisponible", "Le service est momentanément indisponible."),
    };

    public static IServiceCollection AjouterConventionsHttp(this IServiceCollection services, IConfiguration configuration)
    {
        // JSON : camelCase (défaut du web), énumérations en chaînes, instants en UTC « …Z ».
        services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
            o.SerializerOptions.Converters.Add(new InstantUtcJsonConverter());
        });

        // ProblemDetails partout : erreurs des endpoints, 404/405 (UseStatusCodePages), exceptions (UseExceptionHandler).
        services.AddProblemDetails(o => o.CustomizeProblemDetails = c =>
        {
            var probleme = c.ProblemDetails;
            var status = probleme.Status ?? c.HttpContext.Response.StatusCode;
            // Les types par défaut d'ASP.NET Core pointent vers la RFC 9110 : le contrat dit « about:blank ».
            if (probleme.Type is null || probleme.Type.StartsWith("https://tools.ietf.org/", StringComparison.Ordinal))
                probleme.Type = TypesProbleme.ParDefaut;
            // Titres anglais générés par le framework (404, 405…) → titres et phrases en français.
            var titreParDefaut = probleme.Title is null
                || probleme.Title == ReasonPhrases.GetReasonPhrase(status)
                || probleme.Title == TitreErreur500ParDefaut;
            if (titreParDefaut && TitresFrancais.TryGetValue(status, out var francais))
            {
                probleme.Title = francais.Titre;
                probleme.Detail ??= francais.Detail;
            }
        });
        services.AddExceptionHandler<GestionnaireExceptions>();

        services.AddOptions<OptionsBff>().Bind(configuration.GetSection(OptionsBff.Section)).ValidateDataAnnotations().ValidateOnStart();
        services.AddOptions<OptionsLimiteIp>().Bind(configuration.GetSection(OptionsLimiteIp.Section)).ValidateDataAnnotations().ValidateOnStart();

        // Limite par IP (en mémoire, propre à chaque instance) : fenêtre glissante, sans file d'attente.
        services.AddRateLimiter(o =>
        {
            o.AddPolicy(PolitiquesLimite.ConnexionParIp, contexte =>
            {
                var limite = contexte.RequestServices.GetRequiredService<IOptions<OptionsLimiteIp>>().Value;
                return RateLimitPartition.GetSlidingWindowLimiter(IpClient.Lire(contexte), _ => new SlidingWindowRateLimiterOptions
                {
                    PermitLimit = limite.Requetes,
                    Window = TimeSpan.FromSeconds(limite.FenetreSecondes),
                    SegmentsPerWindow = 6,
                    QueueLimit = 0,
                });
            });
            o.OnRejected = async (refus, ct) =>
            {
                var contexte = refus.HttpContext;
                var limite = contexte.RequestServices.GetRequiredService<IOptions<OptionsLimiteIp>>().Value;
                var secondes = refus.Lease.TryGetMetadata(MetadataName.RetryAfter, out var attente)
                    ? ReglesBlocage.SecondesRetryAfter(attente)
                    : limite.FenetreSecondes;
                contexte.Response.Headers.RetryAfter = secondes.ToString(CultureInfo.InvariantCulture);
                await Problemes.EcrireAsync(contexte, Problemes.TropDeTentatives("Trop de tentatives de connexion. Réessayez plus tard."));
            };
        });

        return services;
    }
}
