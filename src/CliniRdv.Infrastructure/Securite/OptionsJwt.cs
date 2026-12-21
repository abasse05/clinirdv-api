using Microsoft.Extensions.Options;

namespace CliniRdv.Infrastructure.Securite;

/// <summary>
/// Réglages des jetons d'accès (section <c>Jwt</c> ; variables <c>Jwt__CleSignature</c>, <c>Jwt__Emetteur</c>,
/// <c>Jwt__Audience</c>). La clé n'est jamais versionnée : user-secrets en développement, variable d'environnement ailleurs.
/// </summary>
public sealed class OptionsJwt
{
    public const string Section = "Jwt";

    /// <summary>Clé HMAC-SHA256 encodée en base64, 32 octets au moins (<c>openssl rand -base64 48</c>).</summary>
    public string CleSignature { get; set; } = "";

    public string Emetteur { get; set; } = "clinirdv-api";

    public string Audience { get; set; } = "clinirdv-bff";

    public byte[] OctetsCle() => Convert.FromBase64String(CleSignature);
}

/// <summary>Validation au démarrage (<c>ValidateOnStart</c>) : l'API refuse de démarrer sans clé solide.</summary>
internal sealed class ValidationOptionsJwt : IValidateOptions<OptionsJwt>
{
    public const int OctetsMin = 32;

    public ValidateOptionsResult Validate(string? name, OptionsJwt options)
    {
        if (string.IsNullOrWhiteSpace(options.CleSignature))
            return ValidateOptionsResult.Fail("Jwt:CleSignature manque (variable Jwt__CleSignature, base64 de 32 octets au moins : openssl rand -base64 48).");
        byte[] octets;
        try
        {
            octets = options.OctetsCle();
        }
        catch (FormatException)
        {
            return ValidateOptionsResult.Fail("Jwt:CleSignature doit être encodée en base64.");
        }
        if (octets.Length < OctetsMin)
            return ValidateOptionsResult.Fail($"Jwt:CleSignature est trop courte : {OctetsMin} octets au moins.");
        if (string.IsNullOrWhiteSpace(options.Emetteur) || string.IsNullOrWhiteSpace(options.Audience))
            return ValidateOptionsResult.Fail("Jwt:Emetteur et Jwt:Audience ne peuvent pas être vides.");
        return ValidateOptionsResult.Success;
    }
}
