using System.Security.Cryptography;
using System.Text;
using CliniRdv.Domaine.Comptes;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace CliniRdv.Infrastructure.Securite;

/// <summary>Issue d'une vérification de mot de passe.</summary>
public enum VerificationMotDePasse
{
    Echec,
    Valide,
    /// <summary>Correct, mais l'empreinte a été calculée avec un coût plus faible que l'actuel : la recalculer.</summary>
    ValideARehacher,
}

/// <summary>
/// Hachage des mots de passe avec le <see cref="PasswordHasher{TUser}"/> d'ASP.NET Core Identity (PBKDF2-HMAC-SHA512,
/// sel aléatoire, format versionné), sans le reste d'Identity. Singleton : sans état, sûr entre threads.
/// </summary>
public sealed class HacheurMotDePasse
{
    /// <summary>Recommandation OWASP pour PBKDF2-HMAC-SHA512 (Identity en fait 100 000 par défaut).</summary>
    public const int Iterations = 210_000;

    private static readonly Utilisateur Aucun = new() { NomComplet = "", Email = "", EmpreinteMotDePasse = "" };

    private readonly PasswordHasher<Utilisateur> _hasher;

    /// <summary>
    /// Empreinte d'un mot de passe aléatoire jamais révélé : on la vérifie pour un compte inconnu, afin que la durée
    /// de réponse ne trahisse pas l'existence du compte (regles-auth.md § 2).
    /// </summary>
    private readonly string _empreinteFantome;

    public HacheurMotDePasse()
    {
        _hasher = new PasswordHasher<Utilisateur>(Options.Create(new PasswordHasherOptions
        {
            CompatibilityMode = PasswordHasherCompatibilityMode.IdentityV3,
            IterationCount = Iterations,
        }));
        _empreinteFantome = _hasher.HashPassword(Aucun, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)));
    }

    public string Hacher(string motDePasse) => _hasher.HashPassword(Aucun, Normaliser(motDePasse));

    /// <summary>
    /// Vérifie <paramref name="motDePasse"/>. Le calcul est fait même sans compte (empreinte fantôme) :
    /// le coût est le même que le compte existe ou non.
    /// </summary>
    public VerificationMotDePasse Verifier(Utilisateur? utilisateur, string motDePasse)
    {
        var resultat = _hasher.VerifyHashedPassword(Aucun, utilisateur?.EmpreinteMotDePasse ?? _empreinteFantome, Normaliser(motDePasse));
        if (utilisateur is null) return VerificationMotDePasse.Echec;
        return resultat switch
        {
            PasswordVerificationResult.Success => VerificationMotDePasse.Valide,
            PasswordVerificationResult.SuccessRehashNeeded => VerificationMotDePasse.ValideARehacher,
            _ => VerificationMotDePasse.Echec,
        };
    }

    /// <summary>Forme Unicode canonique (NFC) : « é » saisi en un ou deux points de code donne la même empreinte.</summary>
    private static string Normaliser(string motDePasse) => motDePasse.Normalize(NormalizationForm.FormC);
}
