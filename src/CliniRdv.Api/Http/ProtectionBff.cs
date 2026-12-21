using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace CliniRdv.Api.Http;

/// <summary>
/// Clé secrète partagée avec le BFF Next.js, seul client de l'API (section <c>Bff</c> ; variables <c>Bff__Cle</c> et,
/// pendant une rotation, <c>Bff__ClePrecedente</c>). Générer : <c>openssl rand -base64 48</c>.
/// </summary>
public sealed class OptionsBff
{
    public const string Section = "Bff";

    [Required(ErrorMessage = "Bff:Cle manque (variable Bff__Cle : openssl rand -base64 48).")]
    [MinLength(32, ErrorMessage = "Bff:Cle est trop courte : 32 caractères au moins.")]
    public string Cle { get; set; } = "";

    [MinLength(32, ErrorMessage = "Bff:ClePrecedente est trop courte : 32 caractères au moins.")]
    public string? ClePrecedente { get; set; }
}

/// <summary>
/// Middleware : exige la clé du BFF dans <c>X-Cle-Bff</c> sur toute route sauf <c>/sante</c>, avant le routage
/// (une requête sans clé n'apprend même pas quelles routes existent). En plus du JWT : l'API peut ainsi être exposée
/// sur Internet si l'hébergement l'impose. Retient aussi l'IP du navigateur transmise par le BFF.
/// </summary>
public sealed class ProtectionBff
{
    public const string EnTeteCle = "X-Cle-Bff";
    public const string EnTeteIpClient = "X-Ip-Client";

    private readonly RequestDelegate _suivant;
    private readonly byte[][] _empreintesCles;

    public ProtectionBff(RequestDelegate suivant, IOptions<OptionsBff> options)
    {
        _suivant = suivant;
        _empreintesCles = new[] { options.Value.Cle, options.Value.ClePrecedente }
            .Where(c => !string.IsNullOrEmpty(c))
            .Select(c => Empreinte(c!))
            .ToArray();
    }

    public async Task InvokeAsync(HttpContext contexte)
    {
        if (contexte.Request.Path.StartsWithSegments("/sante"))
        {
            await _suivant(contexte);
            return;
        }
        if (!CleValide(contexte.Request.Headers[EnTeteCle], _empreintesCles))
        {
            await Problemes.EcrireAsync(contexte, Problemes.ClientNonAutorise());
            return;
        }
        IpClient.Retenir(contexte, contexte.Request.Headers[EnTeteIpClient]);
        await _suivant(contexte);
    }

    /// <summary>
    /// Comparaison en temps constant : on compare les empreintes SHA-256 (même longueur) avec
    /// <see cref="CryptographicOperations.FixedTimeEquals"/>, contre chaque clé, sans sortie anticipée.
    /// </summary>
    internal static bool CleValide(StringValues presentee, IReadOnlyList<byte[]> empreintesCles)
    {
        if (presentee.Count != 1 || string.IsNullOrEmpty(presentee[0])) return false;
        var empreinte = Empreinte(presentee[0]!);
        var valide = false;
        foreach (var attendue in empreintesCles) valide |= CryptographicOperations.FixedTimeEquals(empreinte, attendue);
        return valide;
    }

    internal static byte[] Empreinte(string cle) => SHA256.HashData(Encoding.UTF8.GetBytes(cle));
}

/// <summary>
/// Adresse IP du navigateur. L'API ne voit que l'IP du BFF : celui-ci transmet l'IP du client dans
/// <c>X-Ip-Client</c>, crue uniquement parce que la clé du BFF vient d'être vérifiée. Valeur absente ou mal formée :
/// IP de la connexion. Sert au blocage (IP, e-mail), à la limite par IP et au journal d'audit.
/// </summary>
public static class IpClient
{
    private const string Cle = "clinirdv.ip-client";
    private const string Inconnue = "inconnue";

    public static void Retenir(HttpContext contexte, StringValues entete)
    {
        IPAddress? ip = null;
        if (entete.Count == 1 && IPAddress.TryParse(entete[0], out var lue)) ip = lue;
        contexte.Items[Cle] = Formater(ip ?? contexte.Connection.RemoteIpAddress);
    }

    public static string Lire(HttpContext contexte) =>
        contexte.Items[Cle] as string ?? Formater(contexte.Connection.RemoteIpAddress);

    private static string Formater(IPAddress? ip) =>
        ip is null ? Inconnue : (ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip).ToString();
}
