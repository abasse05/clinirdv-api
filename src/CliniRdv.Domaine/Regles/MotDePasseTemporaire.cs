namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Mot de passe temporaire « Baobab-4827 » : un mot et quatre chiffres, facile à dicter (lib/comptes.ts,
/// <c>genererMotDePasseTemporaire</c>). Valable 24 h, à changer à la première connexion.
/// </summary>
public static class MotDePasseTemporaire
{
    /// <summary>Arbres et fruits de Côte d'Ivoire : la même liste que le front.</summary>
    public static readonly IReadOnlyList<string> Mots =
    [
        "Baobab", "Iroko", "Acajou", "Fromager", "Karite", "Palmier", "Teck", "Niangon",
        "Samba", "Tiama", "Kapokier", "Manguier", "Avocatier", "Cocotier", "Bananier", "Ebene",
    ];

    public static readonly TimeSpan Validite = TimeSpan.FromHours(24);

    /// <summary>
    /// Tire un mot de passe avec <paramref name="aleatoire"/>(n), entier dans [0, n[ : le serveur passe un tirage
    /// cryptographique (<c>RandomNumberGenerator.GetInt32</c>), les tests un tirage fixé.
    /// </summary>
    public static string Generer(Func<int, int> aleatoire)
    {
        ArgumentNullException.ThrowIfNull(aleatoire);
        var mot = Mots[aleatoire(Mots.Count)];
        var chiffres = aleatoire(9000) + 1000;
        return $"{mot}-{chiffres}";
    }
}
