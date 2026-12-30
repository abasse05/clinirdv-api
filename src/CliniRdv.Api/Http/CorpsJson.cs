using System.Text.Json;
using CliniRdv.Domaine.Regles;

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

    /// <summary>La propriété existe-t-elle, même à <c>null</c> (<c>"role" in corps</c> côté front) ?</summary>
    public static bool Contient(JsonElement objet, string nom) => objet.TryGetProperty(nom, out _);

    /// <summary>Entier, ou <c>null</c> (absent, <c>null</c>, pas un nombre entier).</summary>
    public static int? LireEntier(JsonElement objet, string nom) =>
        objet.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : null;

    /// <summary>Booléen, ou <c>null</c> (absent, <c>null</c>, pas un booléen).</summary>
    public static bool? LireBooleen(JsonElement objet, string nom) =>
        objet.TryGetProperty(nom, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    /// <summary>
    /// Texte, ou le JSON brut d'une valeur qui n'en est pas une (<c>123</c>, <c>true</c>…), pour qu'une règle de format
    /// la refuse avec son propre message ; <c>null</c> si absente ou <c>null</c>.
    /// </summary>
    public static string? LireTexteOuBrut(JsonElement objet, string nom)
    {
        if (!objet.TryGetProperty(nom, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        return v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText();
    }

    /// <summary>Un champ tel que le voit <c>typeof</c> côté front : absent, <c>null</c>, texte, booléen ou autre.</summary>
    public static ValeurJson LireValeur(JsonElement objet, string nom)
    {
        if (!objet.TryGetProperty(nom, out var v)) return ValeurJson.Absente;
        return v.ValueKind switch
        {
            JsonValueKind.Null => ValeurJson.Nulle,
            JsonValueKind.String => ValeurJson.Chaine(v.GetString()!),
            JsonValueKind.True => ValeurJson.DeBooleen(true),
            JsonValueKind.False => ValeurJson.DeBooleen(false),
            _ => ValeurJson.Autre,
        };
    }

    /// <summary>Tableau JSON, ou <c>null</c> (absent, <c>null</c>, pas un tableau).</summary>
    public static JsonElement? LireTableau(JsonElement objet, string nom) =>
        objet.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.Array ? v : null;
}
