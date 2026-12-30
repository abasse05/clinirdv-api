using CliniRdv.Domaine.Audit;

namespace CliniRdv.Domaine.Regles;

/// <summary>Filtres de la lecture du journal : <c>null</c> = pas de filtre.</summary>
public sealed record FiltreAudit(Guid? UtilisateurId, TypeAudit? Type, PlageJours? Plage);

/// <summary>
/// Filtres du journal d'audit (<c>lireFiltresAudit</c> de lib/audit.ts), mêmes messages et même ordre : utilisateur, type,
/// puis période. Le journal est en ajout seul : aucune règle de modification ni de suppression.
/// </summary>
public static class ReglesAudit
{
    public const int TailleDefaut = 20;
    public const int TailleMax = 50;
    public const int PageMax = 9999;
    public const int PlageMaxJours = 366;

    /// <summary>
    /// Un paramètre absent vaut <c>null</c>. <paramref name="utilisateur"/> doit être un GUID : les identifiants de l'API en
    /// sont tous. Renvoie le filtre, ou le message du 400.
    /// </summary>
    public static (FiltreAudit? Filtre, string? Erreur) LireFiltres(string? utilisateur, string? type, string? du, string? au)
    {
        Guid? utilisateurId = null;
        if (utilisateur is not null)
        {
            if (!Guid.TryParse(utilisateur, out var id)) return (null, "« utilisateur » doit être un identifiant de compte.");
            utilisateurId = id;
        }

        TypeAudit? typeAudit = null;
        if (type is not null)
        {
            // Comparaison exacte aux noms : Enum.TryParse accepterait aussi « 3 » ou « Creation, Compte ».
            if (Array.IndexOf(Enum.GetNames<TypeAudit>(), type) < 0)
                return (null, $"« type » doit valoir {string.Join(", ", Enum.GetNames<TypeAudit>())}.");
            typeAudit = Enum.Parse<TypeAudit>(type);
        }

        if (du is null != au is null) return (null, "« du » et « au » vont ensemble.");
        if (du is null) return (new FiltreAudit(utilisateurId, typeAudit, null), null);
        if (!JourClinique.EssayerLireJourCalculable(du, out var debut) || !JourClinique.EssayerLireJourCalculable(au, out var fin))
            return (null, "« du » et « au » doivent être des dates AAAA-MM-JJ.");
        var plage = new PlageJours(debut, fin);
        if (plage.Jours < 1) return (null, "« du » doit précéder ou égaler « au ».");
        if (plage.Jours > PlageMaxJours) return (null, $"La période couvre au plus {PlageMaxJours} jours.");
        return (new FiltreAudit(utilisateurId, typeAudit, plage), null);
    }
}
