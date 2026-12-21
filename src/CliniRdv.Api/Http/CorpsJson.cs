using System.Text.Json;

namespace CliniRdv.Api.Http;

/// <summary>Un champ texte lu dans un corps JSON : absent (ou <c>null</c>), présent mais pas une chaîne, ou une chaîne.</summary>
public readonly record struct ChampTexte(bool Present, string? Valeur)
{
    public bool EstChaine => Valeur is not null;
}

/// <summary>
/// Lecture manuelle du corps JSON des routes d'authentification : l'ordre des contrôles et les messages imposés
/// par le cahier des charges (regles-auth.md § 5) demandent de savoir si un champ est absent, mal typé ou trop long,
/// ce que la liaison automatique vers un type C# ne dit pas.
/// </summary>
public static class CorpsJson
{
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 16 };

    /// <summary>Le corps comme objet JSON, ou une réponse 400 (corps absent, invalide, ou qui n'est pas un objet).</summary>
    public static async Task<(JsonElement Objet, IResult? Erreur)> LireObjetAsync(HttpRequest requete, CancellationToken ct)
    {
        try
        {
            using var document = await JsonDocument.ParseAsync(requete.Body, Options, ct);
            if (document.RootElement.ValueKind == JsonValueKind.Object) return (document.RootElement.Clone(), null);
        }
        catch (JsonException)
        {
            // Corps vide ou JSON mal formé : même réponse qu'un corps qui n'est pas un objet.
        }
        return (default, Problemes.RequeteInvalide("Le corps de la requête doit être un objet JSON."));
    }

    public static ChampTexte LireTexte(JsonElement objet, string nom)
    {
        if (!objet.TryGetProperty(nom, out var valeur) || valeur.ValueKind == JsonValueKind.Null) return new ChampTexte(false, null);
        return valeur.ValueKind == JsonValueKind.String ? new ChampTexte(true, valeur.GetString()) : new ChampTexte(true, null);
    }
}
