using System.Globalization;
using CliniRdv.Domaine.Comptes;

namespace CliniRdv.Domaine.Audit;

/// <summary>
/// Entrée du journal d'audit, en ajout seul : jamais modifiée ni supprimée (docs/api/regles-audit.md).
/// Jamais de mot de passe ni de jeton, même temporaire.
/// </summary>
public sealed class EntreeAudit
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Numéro croissant attribué par la base (identité PostgreSQL).</summary>
    public long Numero { get; set; }

    public DateTimeOffset Date { get; set; }

    /// <summary>Auteur ; <c>null</c> pour une tentative de connexion d'une adresse inconnue.</summary>
    public Guid? UtilisateurId { get; set; }

    /// <summary>Nom de l'auteur, ou l'e-mail saisi pour une adresse inconnue.</summary>
    public required string UtilisateurNom { get; set; }

    public Role? UtilisateurRole { get; set; }

    public TypeAudit Type { get; set; }

    /// <summary>Libellé de l'action, par exemple « Connexion refusée ».</summary>
    public required string Action { get; set; }

    public TypeEntite EntiteType { get; set; }

    public string? EntiteId { get; set; }

    public required string EntiteLibelle { get; set; }

    public string? Poste { get; set; }

    public string? AdresseIp { get; set; }

    /// <summary>Valeurs avant / après d'une modification.</summary>
    public List<ChangementChamp> Changements { get; set; } = [];

    /// <summary>Champs restés identiques, pour l'affichage complet.</summary>
    public List<ChampInchange> ChampsInchanges { get; set; } = [];

    /// <summary>Référence lisible, par exemple « AUD-20261207-0418 ».</summary>
    public string Reference => string.Create(CultureInfo.InvariantCulture, $"AUD-{Date.UtcDateTime:yyyyMMdd}-{Numero:D4}");

    /// <summary>Auteur connu (compte).</summary>
    public static EntreeAudit Par(Utilisateur auteur, DateTimeOffset date, TypeAudit type, string action,
        TypeEntite entiteType, string? entiteId, string entiteLibelle, string? adresseIp) => new()
    {
        Date = date,
        UtilisateurId = auteur.Id,
        UtilisateurNom = auteur.NomComplet,
        UtilisateurRole = auteur.Role,
        Type = type,
        Action = action,
        EntiteType = entiteType,
        EntiteId = entiteId,
        EntiteLibelle = entiteLibelle,
        AdresseIp = adresseIp,
    };

    /// <summary>Auteur inconnu : tentative de connexion d'une adresse sans compte (id et rôle <c>null</c>).</summary>
    public static EntreeAudit Anonyme(string emailSaisi, DateTimeOffset date, TypeAudit type, string action,
        TypeEntite entiteType, string entiteLibelle, string? adresseIp) => new()
    {
        Date = date,
        UtilisateurNom = emailSaisi,
        Type = type,
        Action = action,
        EntiteType = entiteType,
        EntiteLibelle = entiteLibelle,
        AdresseIp = adresseIp,
    };
}

/// <summary>Un champ modifié : libellé lisible et valeurs avant / après (déjà formatées pour l'affichage).</summary>
public sealed class ChangementChamp
{
    public required string Champ { get; set; }
    public required string Libelle { get; set; }
    public string? Avant { get; set; }
    public string? Apres { get; set; }
}

/// <summary>Un champ resté identique lors d'une modification.</summary>
public sealed class ChampInchange
{
    public required string Libelle { get; set; }
    public string? Valeur { get; set; }
}
