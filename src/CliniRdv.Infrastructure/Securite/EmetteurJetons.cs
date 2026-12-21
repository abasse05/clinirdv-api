using System.Security.Claims;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.Sessions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CliniRdv.Infrastructure.Securite;

/// <summary>Noms des claims du jeton d'accès.</summary>
public static class ClaimsCliniRdv
{
    public const string Sujet = JwtRegisteredClaimNames.Sub;
    public const string Role = "role";
    /// <summary>Génération de session du compte : refusée dès qu'elle est dépassée (révocation immédiate).</summary>
    public const string Generation = "gen";
    /// <summary>Identifiant de la session (<see cref="SessionConnexion"/>).</summary>
    public const string Session = "sid";
    /// <summary>Ajouté côté serveur à la validation (jamais dans le jeton) : mot de passe temporaire à changer.</summary>
    public const string MotDePasseAChanger = "clinirdv:mdp-a-changer";
}

/// <summary>Émet les jetons d'accès JWT (HS256). Singleton.</summary>
public sealed class EmetteurJetons(IOptions<OptionsJwt> options)
{
    private readonly JsonWebTokenHandler _handler = new();
    private readonly OptionsJwt _options = options.Value;
    private readonly SigningCredentials _signature = new(new SymmetricSecurityKey(options.Value.OctetsCle()), SecurityAlgorithms.HmacSha256);

    /// <summary>Clé de vérification, partagée avec la configuration de JwtBearer.</summary>
    public static SymmetricSecurityKey Cle(OptionsJwt options) => new(options.OctetsCle());

    public (string Jeton, DateTimeOffset ExpireLe) Creer(Utilisateur utilisateur, SessionConnexion session, DateTimeOffset maintenant)
    {
        var expireLe = ReglesSession.FinJetonAcces(maintenant, session.ExpireLe);
        var descripteur = new SecurityTokenDescriptor
        {
            Issuer = _options.Emetteur,
            Audience = _options.Audience,
            IssuedAt = maintenant.UtcDateTime,
            NotBefore = maintenant.UtcDateTime,
            Expires = expireLe.UtcDateTime,
            SigningCredentials = _signature,
            Claims = new Dictionary<string, object>
            {
                [ClaimsCliniRdv.Sujet] = utilisateur.Id.ToString(),
                [ClaimsCliniRdv.Role] = utilisateur.Role.ToString(),
                [ClaimsCliniRdv.Generation] = session.Generation,
                [ClaimsCliniRdv.Session] = session.Id.ToString(),
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString(),
            },
        };
        return (_handler.CreateToken(descripteur), expireLe);
    }

    /// <summary>Lit les identifiants du jeton validé ; <c>false</c> si un claim manque ou est mal formé.</summary>
    public static bool LireIdentite(ClaimsPrincipal principal, out Guid utilisateurId, out Guid sessionId, out int generation)
    {
        sessionId = Guid.Empty;
        generation = 0;
        return Guid.TryParse(principal.FindFirstValue(ClaimsCliniRdv.Sujet), out utilisateurId)
            && Guid.TryParse(principal.FindFirstValue(ClaimsCliniRdv.Session), out sessionId)
            && int.TryParse(principal.FindFirstValue(ClaimsCliniRdv.Generation), out generation);
    }
}
