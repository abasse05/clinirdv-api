using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace CliniRdv.Infrastructure.Securite;

/// <summary>
/// Jeton de rafraîchissement opaque : 32 octets aléatoires (256 bits) en base64url. Seule son empreinte SHA-256
/// est stockée : un hachage rapide suffit, car le jeton est long et aléatoire (aucune attaque par dictionnaire).
/// </summary>
public static class JetonOpaque
{
    private const int Octets = 32;
    /// <summary>Longueur en base64url sans remplissage de 32 octets.</summary>
    public const int Longueur = 43;

    public static (string Brut, byte[] Empreinte) Generer()
    {
        var brut = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(Octets));
        return (brut, Empreinte(brut));
    }

    /// <summary>Empreinte d'un jeton présenté, ou <c>null</c> s'il n'a pas la forme attendue (rien n'est cherché en base).</summary>
    public static byte[]? EmpreinteSiBienForme(string? brut) =>
        brut is { Length: Longueur } && Base64Url.IsValid(brut) ? Empreinte(brut) : null;

    private static byte[] Empreinte(string brut) => SHA256.HashData(Encoding.ASCII.GetBytes(brut));
}
