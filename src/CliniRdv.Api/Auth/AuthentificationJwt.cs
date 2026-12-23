using System.Security.Claims;
using CliniRdv.Api.Http;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Infrastructure;
using CliniRdv.Infrastructure.Auth;
using CliniRdv.Infrastructure.Securite;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace CliniRdv.Api.Auth;

/// <summary>Noms des politiques d'autorisation.</summary>
public static class Politiques
{
    /// <summary>Connecté, même avec un mot de passe temporaire à changer : changement de mot de passe uniquement.</summary>
    public const string MotDePasseAChangerPermis = "mot-de-passe-a-changer-permis";

    /// <summary>Admin, mot de passe changé (gestion des comptes et des fiches médecins).</summary>
    public const string Admin = "admin";

    /// <summary>Secrétaire ou Admin, mot de passe changé (ceux qui reprogramment les RDV).</summary>
    public const string SecretaireOuAdmin = "secretaire-ou-admin";
}

/// <summary>
/// Exigence d'autorisation : le mot de passe temporaire a été changé. Elle fait partie de la politique par défaut :
/// tant qu'elle échoue, toute route répond 403 <c>mot-de-passe-a-changer</c> (regles-auth.md § 4).
/// </summary>
public sealed class ExigenceMotDePasseChange : AuthorizationHandler<ExigenceMotDePasseChange>, IAuthorizationRequirement
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ExigenceMotDePasseChange requirement)
    {
        if (context.User.Identity?.IsAuthenticated == true && !context.User.HasClaim(c => c.Type == ClaimsCliniRdv.MotDePasseAChanger))
            context.Succeed(requirement);
        return Task.CompletedTask;
    }
}

/// <summary>Authentification par jeton d'accès JWT (Bearer) et autorisation par politiques.</summary>
public static class AuthentificationJwt
{
    public static readonly TimeSpan ToleranceHorloge = TimeSpan.FromSeconds(30);

    public static IServiceCollection AjouterAuthentificationJwt(this IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Configuration différée : les options JwtBearer sont construites à la première requête, à partir d'autres
        // services (options Jwt validées, horloge injectable).
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<OptionsJwt>, TimeProvider>((o, jwt, horloge) =>
            {
                o.MapInboundClaims = false; // garder « sub », « role »… tels quels, sans les noms longs de WS-Federation
                o.TimeProvider = horloge;
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidIssuer = jwt.Value.Emetteur,
                    ValidAudience = jwt.Value.Audience,
                    IssuerSigningKey = EmetteurJetons.Cle(jwt.Value),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateIssuerSigningKey = true,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = ToleranceHorloge,
                    NameClaimType = ClaimsCliniRdv.Sujet,
                    RoleClaimType = ClaimsCliniRdv.Role,
                    // Durée de vie vérifiée avec l'horloge injectée (et non DateTime.UtcNow) : testable.
                    LifetimeValidator = (debut, fin, _, p) =>
                    {
                        var maintenant = horloge.GetUtcNow().UtcDateTime;
                        return fin is { } f && f > maintenant - p.ClockSkew && (debut is not { } d || d <= maintenant + p.ClockSkew);
                    },
                };
                o.Events = new JwtBearerEvents { OnTokenValidated = VerifierSessionAsync };
            });

        // Politique stricte : connecté ET mot de passe changé. Elle s'applique aux routes sans attribut
        // (FallbackPolicy) comme à celles qui demandent une autorisation sans nom (DefaultPolicy).
        var stricte = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new ExigenceMotDePasseChange())
            .Build();
        // Les politiques de rôle repartent de la politique stricte : une politique nommée REMPLACE la politique par
        // défaut sur la route qui la demande ; un simple RequireRole oublierait l'exigence « mot de passe changé ».
        var admin = new AuthorizationPolicyBuilder(stricte).RequireRole(nameof(Role.Admin)).Build();
        var secretaireOuAdmin = new AuthorizationPolicyBuilder(stricte).RequireRole(nameof(Role.Secretaire), nameof(Role.Admin)).Build();
        services.AddAuthorizationBuilder()
            .SetDefaultPolicy(stricte)
            .SetFallbackPolicy(stricte)
            .AddPolicy(Politiques.Admin, admin)
            .AddPolicy(Politiques.SecretaireOuAdmin, secretaireOuAdmin)
            .AddPolicy(Politiques.MotDePasseAChangerPermis, p => p
                .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser());
        services.AddSingleton<IAuthorizationHandler, ExigenceMotDePasseChange>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, ReponsesAutorisation>();
        return services;
    }

    /// <summary>
    /// Après la vérification cryptographique du jeton : la session doit être ouverte, non expirée, de la génération
    /// courante du compte, et le compte actif (une requête indexée). Sinon le jeton est refusé : révocation immédiate.
    /// </summary>
    private static async Task VerifierSessionAsync(TokenValidatedContext contexte)
    {
        if (contexte.Principal?.Identity is not ClaimsIdentity identite
            || !EmetteurJetons.LireIdentite(contexte.Principal, out var utilisateurId, out var sessionId, out var generation))
        {
            contexte.Fail("Jeton incomplet.");
            return;
        }
        var service = contexte.HttpContext.RequestServices.GetRequiredService<ServiceAuthentification>();
        var etat = await service.LireEtatSessionAsync(utilisateurId, sessionId, generation, contexte.HttpContext.RequestAborted);
        if (etat is null)
        {
            contexte.Fail("Session révoquée ou expirée.");
            return;
        }
        if (etat.DoitChangerMotDePasse) identite.AddClaim(new Claim(ClaimsCliniRdv.MotDePasseAChanger, "true"));
    }
}

/// <summary>Utilisateur de la requête, lu dans le jeton déjà validé (identifiant, rôle) et l'IP transmise par le BFF.</summary>
public static class ActeurHttp
{
    /// <summary>Faux si un claim manque : l'endpoint répond alors 401 (ne devrait pas arriver après la politique).</summary>
    public static bool EssayerLire(HttpContext contexte, out Acteur acteur)
    {
        acteur = null!;
        if (!EmetteurJetons.LireIdentite(contexte.User, out var id, out _, out _)
            || !Enum.TryParse<Role>(contexte.User.FindFirstValue(ClaimsCliniRdv.Role), out var role))
            return false;
        acteur = new Acteur(id, role, IpClient.Lire(contexte));
        return true;
    }
}

/// <summary>
/// Réponses 401/403 de l'autorisation en ProblemDetails, avec le bon <c>type</c>, au lieu des réponses vides par
/// défaut. Le 403 « mot de passe à changer » l'emporte sur un 403 de rôle.
/// </summary>
public sealed class ReponsesAutorisation : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _parDefaut = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Challenged)
        {
            context.Response.Headers.WWWAuthenticate = "Bearer";
            await Problemes.EcrireAsync(context, Problemes.SessionExpiree());
            return;
        }
        if (authorizeResult.Forbidden)
        {
            var motDePasse = authorizeResult.AuthorizationFailure?.FailedRequirements.OfType<ExigenceMotDePasseChange>().Any() == true;
            await Problemes.EcrireAsync(context, motDePasse ? Problemes.MotDePasseAChanger() : Problemes.AccesRefuse());
            return;
        }
        await _parDefaut.HandleAsync(next, context, policy, authorizeResult);
    }
}
