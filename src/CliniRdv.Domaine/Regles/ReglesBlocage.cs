using CliniRdv.Domaine.Sessions;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Blocage après plusieurs échecs, par couple (IP, e-mail) : 5 échecs en 15 minutes bloquent ce couple
/// 15 minutes (regles-auth.md § 3). La fenêtre part du premier échec de la série.
/// </summary>
public static class ReglesBlocage
{
    public const int EchecsMax = 5;
    public static readonly TimeSpan Fenetre = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DureeBlocage = TimeSpan.FromMinutes(15);

    /// <summary>Temps de blocage restant, ou <c>null</c> si le couple n'est pas bloqué.</summary>
    public static TimeSpan? AttenteRestante(TentativesConnexion? tentatives, DateTimeOffset maintenant) =>
        tentatives?.BloqueJusqua is { } fin && fin > maintenant ? fin - maintenant : null;

    /// <summary>Valeur de l'en-tête <c>Retry-After</c> : secondes entières, arrondies au-dessus, au moins 1.</summary>
    public static int SecondesRetryAfter(TimeSpan attente) => Math.Max(1, (int)Math.Ceiling(attente.TotalSeconds));

    /// <summary>
    /// Enregistre un échec. Une série plus vieille que la fenêtre repart de zéro. Au 5ᵉ échec, le couple est bloqué
    /// et le compteur remis à zéro. Renvoie le rang de cet échec dans la série (1 à 5) et s'il déclenche le blocage.
    /// </summary>
    public static (int Rang, bool Bloque) EnregistrerEchec(TentativesConnexion tentatives, DateTimeOffset maintenant)
    {
        if (tentatives.PremierEchec is not { } debut || maintenant - debut >= Fenetre)
        {
            tentatives.NombreEchecs = 0;
            tentatives.PremierEchec = maintenant;
        }

        tentatives.NombreEchecs++;
        var rang = tentatives.NombreEchecs;
        if (rang < EchecsMax) return (rang, false);

        tentatives.BloqueJusqua = maintenant + DureeBlocage;
        tentatives.NombreEchecs = 0;
        tentatives.PremierEchec = null;
        return (rang, true);
    }

    /// <summary>La ligne ne sert plus à rien (ni série en cours, ni blocage) : elle peut être supprimée.</summary>
    public static bool Perimee(TentativesConnexion tentatives, DateTimeOffset maintenant) =>
        (tentatives.BloqueJusqua is not { } fin || fin <= maintenant)
        && (tentatives.PremierEchec is not { } debut || maintenant - debut >= Fenetre);
}
