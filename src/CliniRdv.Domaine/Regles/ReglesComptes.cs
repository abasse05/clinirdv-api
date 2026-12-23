using System.Text.RegularExpressions;
using CliniRdv.Domaine.Comptes;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Compte tel que reçu à la création. <see cref="MedecinIdMalType"/> : <c>medecinId</c> présent mais ni chaîne ni
/// <c>null</c>. Les autres champs valent <c>null</c> s'ils sont absents ou mal typés.
/// </summary>
public sealed record SaisieCompte(string? NomComplet, string? Email, string? Role, string? MedecinId, bool MedecinIdMalType = false);

/// <summary>Compte validé : nom nettoyé, e-mail normalisé, rôle, fiche demandée (texte brut, contrôlée ensuite).</summary>
public sealed record DonneesCompte(string NomComplet, string Email, Role Role, string? MedecinId);

public sealed record ResultatCompte(DonneesCompte? Donnees, IReadOnlyList<ErreurChamp> Erreurs)
{
    public bool Ok => Donnees is not null;
}

/// <summary>Raison stable d'un 409 <c>compte-protege</c> (<c>RAISONS_PROTECTION_COMPTE</c>) et sa phrase (<c>MESSAGES_PROTECTION</c>).</summary>
public sealed record RaisonProtection(string Code, string Message)
{
    public static readonly RaisonProtection SoiMemeDesactivation = new("soi-meme-desactivation", "Vous ne pouvez pas désactiver votre propre compte.");
    public static readonly RaisonProtection SoiMemeRole = new("soi-meme-role", "Vous ne pouvez pas retirer votre propre rôle Admin.");
    public static readonly RaisonProtection SoiMemeReinitialisation = new("soi-meme-reinitialisation", "Vous ne pouvez pas réinitialiser votre propre mot de passe ici.");
    public static readonly RaisonProtection DernierAdmin = new("dernier-admin", "Il doit toujours rester au moins un compte Admin actif.");
}

/// <summary>Action de l'Admin sur un compte, soumise aux protections.</summary>
public abstract record ActionCompte
{
    private ActionCompte() { }

    public sealed record ChangerRole(Role Role) : ActionCompte;

    public sealed record ChangerActif(bool Actif) : ActionCompte;

    public sealed record Reinitialiser : ActionCompte;
}

/// <summary>Ce que les protections lisent d'un compte.</summary>
public sealed record CompteProtege(Guid Id, Role Role, bool Actif);

/// <summary>Fiche médecin visée par un rattachement : son identifiant et le compte qui la tient déjà, s'il y en a un.</summary>
public sealed record FicheRattachement(Guid Id, Guid? CompteId);

/// <summary>
/// Règles des comptes utilisateurs (lib/comptes.ts, mêmes messages) : validation de la création, rattachement à une
/// fiche médecin, protections (soi-même, dernier Admin actif), tri de la liste.
/// </summary>
public static partial class ReglesComptes
{
    public const int NomCompletMax = 120;

    /// <summary>Libellés des champs pour le <c>detail</c> d'un 400 (« Vérifiez : adresse e-mail. »).</summary>
    public static readonly IReadOnlyDictionary<string, string> LibellesChamps = new Dictionary<string, string>
    {
        ["nomComplet"] = "nom et prénoms",
        ["email"] = "adresse e-mail",
        ["role"] = "rôle",
        ["medecinId"] = "fiche médecin",
    };

    /// <summary>Libellé court d'un rôle dans une liste et dans le journal (<c>ROLE_COURT</c>).</summary>
    public static string RoleCourt(Role role) => role switch
    {
        Role.Admin => "Admin",
        Role.Secretaire => "Secrétaire",
        Role.Medecin => "Médecin",
        _ => throw new ArgumentOutOfRangeException(nameof(role)),
    };

    /// <summary>Rôle écrit exactement comme l'énumération (<c>Secretaire</c>, <c>Medecin</c>, <c>Admin</c>), casse comprise.</summary>
    public static bool EssayerLireRole(string? valeur, out Role role)
    {
        role = default;
        return valeur is not null && Enum.GetNames<Role>().Contains(valeur, StringComparer.Ordinal) && Enum.TryParse(valeur, out role);
    }

    /// <summary>Corps de la création → données, ou erreurs par champ (<c>validerCompte</c>).</summary>
    public static ResultatCompte Valider(SaisieCompte saisie)
    {
        ArgumentNullException.ThrowIfNull(saisie);
        var erreurs = new List<ErreurChamp>();

        var nomComplet = saisie.NomComplet is null ? "" : Noms.NettoyerTexte(saisie.NomComplet);
        if (nomComplet.Length == 0) erreurs.Add(new("nomComplet", "Le nom et les prénoms sont obligatoires."));
        else if (nomComplet.Length > NomCompletMax) erreurs.Add(new("nomComplet", $"{NomCompletMax} caractères au plus."));
        else if (!Noms.EstNomValide(nomComplet)) erreurs.Add(new("nomComplet", "Lettres, espaces, apostrophes et traits d’union uniquement."));

        var email = saisie.Email is null ? "" : Regles.Email.Normaliser(saisie.Email);
        if (email.Length == 0) erreurs.Add(new("email", "L’adresse e-mail est obligatoire."));
        else if (email.Length > Regles.Email.LongueurMax || !FormeEmail().IsMatch(email))
            erreurs.Add(new("email", "Adresse e-mail invalide, par exemple prenom.nom@lespalmiers.ci."));

        var roleValide = EssayerLireRole(saisie.Role, out var role);
        if (!roleValide) erreurs.Add(new("role", "Choisissez un rôle."));

        var medecinId = string.IsNullOrEmpty(saisie.MedecinId) ? null : saisie.MedecinId;
        if (saisie.MedecinIdMalType) erreurs.Add(new("medecinId", "Fiche médecin invalide."));
        else if (roleValide && role == Role.Medecin && medecinId is null) erreurs.Add(new("medecinId", "Choisissez la fiche médecin à rattacher."));
        else if (roleValide && role != Role.Medecin && medecinId is not null) erreurs.Add(new("medecinId", "Seul un compte Médecin se rattache à une fiche médecin."));

        return erreurs.Count > 0
            ? new ResultatCompte(null, erreurs)
            : new ResultatCompte(new DonneesCompte(nomComplet, email, role, medecinId), erreurs);
    }

    /// <summary>
    /// Rattachement demandé (<c>refusRattachement</c>) : message d'erreur, ou <c>null</c>. Rôle Médecin : une fiche
    /// existante (<paramref name="fiche"/> non nulle), sans compte ou déjà rattachée à ce compte. Autre rôle : aucune fiche.
    /// </summary>
    public static string? RefusRattachement(Role role, string? medecinId, FicheRattachement? fiche, Guid? compteId = null)
    {
        if (role != Role.Medecin) return medecinId is not null ? "Seul un compte Médecin se rattache à une fiche médecin." : null;
        if (medecinId is null) return "Choisissez la fiche médecin à rattacher.";
        if (fiche is null) return "Cette fiche médecin n’existe pas.";
        if (fiche.CompteId is { } tenue && tenue != compteId) return "Cette fiche médecin est déjà rattachée à un autre compte.";
        return null;
    }

    /// <summary>
    /// L'action est-elle refusée pour protéger les comptes (<c>refusProtectionCompte</c>) ? Renvoie la raison, ou
    /// <c>null</c>. Les règles « soi-même » passent avant « dernier Admin » ; la réactivation et le passage au rôle Admin
    /// ne sont jamais refusés. <paramref name="autresAdminsActifs"/> : Admins actifs autres que la cible.
    /// </summary>
    public static RaisonProtection? RefusProtection(Guid acteurId, CompteProtege cible, ActionCompte action, int autresAdminsActifs)
    {
        ArgumentNullException.ThrowIfNull(cible);
        var soiMeme = cible.Id == acteurId;
        if (action is ActionCompte.Reinitialiser) return soiMeme ? RaisonProtection.SoiMemeReinitialisation : null;

        var retireUnAdminActif = cible.Role == Role.Admin && cible.Actif && action switch
        {
            ActionCompte.ChangerActif a => !a.Actif,
            ActionCompte.ChangerRole r => r.Role != Role.Admin,
            _ => false,
        };
        if (!retireUnAdminActif) return null;
        if (soiMeme) return action is ActionCompte.ChangerActif ? RaisonProtection.SoiMemeDesactivation : RaisonProtection.SoiMemeRole;
        return autresAdminsActifs == 0 ? RaisonProtection.DernierAdmin : null;
    }

    /// <summary>Tri de la liste (<c>comparerComptes</c>) : actifs d'abord, puis Admin, Secrétaires, Médecins, puis nom (sans « Dr »).</summary>
    public static int Comparer(Utilisateur a, Utilisateur b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var actifs = b.Actif.CompareTo(a.Actif);
        if (actifs != 0) return actifs;
        var roles = OrdreRole(a.Role).CompareTo(OrdreRole(b.Role));
        if (roles != 0) return roles;
        return Noms.Francais.Compare(Noms.NormaliserNom(Noms.SansDr(a.NomComplet)), Noms.NormaliserNom(Noms.SansDr(b.NomComplet)));
    }

    private static int OrdreRole(Role role) => role switch { Role.Admin => 0, Role.Secretaire => 1, _ => 2 };

    /// <summary>Forme d'une adresse (contrôle de saisie, pas d'existence) : <c>/^[^\s@]+@[^\s@]+\.[^\s@]+$/</c>.</summary>
    [GeneratedRegex(@"^[^\s@]+@[^\s@]+\.[^\s@]+$")]
    private static partial Regex FormeEmail();
}
