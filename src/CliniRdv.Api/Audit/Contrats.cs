using System.Text.Json.Serialization;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Infrastructure.Audit;

namespace CliniRdv.Api.Audit;

// Formes JSON du journal d'audit (AuditEntry et PageResult de lib/types.ts), champ pour champ et dans le même ordre.

/// <summary>Auteur ; id et rôle <c>null</c> pour une tentative de connexion d'une adresse inconnue.</summary>
public sealed record AuteurAuditJson(Guid? Id, string NomComplet, Role? Role);

public sealed record EntiteAuditJson(TypeEntite Type, string? Id, string Libelle);

public sealed record ChangementJson(string Champ, string Libelle, string? Avant, string? Apres);

public sealed record ChampInchangeJson(string Libelle, string? Valeur);

/// <summary><c>AuditEntry</c>. <c>changements</c> et <c>champsInchanges</c> sont absents (et non vides) quand il n'y en a pas.</summary>
public sealed record EntreeAuditJson(
    Guid Id,
    string Reference,
    DateTimeOffset Date,
    AuteurAuditJson Utilisateur,
    TypeAudit Type,
    string Action,
    EntiteAuditJson Entite,
    string? Poste,
    string? AdresseIp,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ChangementJson>? Changements,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<ChampInchangeJson>? ChampsInchanges)
{
    public static EntreeAuditJson Depuis(EntreeAudit e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new(e.Id, e.Reference, e.Date, new(e.UtilisateurId, e.UtilisateurNom, e.UtilisateurRole), e.Type, e.Action,
            new(e.EntiteType, e.EntiteId, e.EntiteLibelle), e.Poste, e.AdresseIp,
            e.Changements.Count == 0 ? null : [.. e.Changements.Select(c => new ChangementJson(c.Champ, c.Libelle, c.Avant, c.Apres))],
            e.ChampsInchanges.Count == 0 ? null : [.. e.ChampsInchanges.Select(c => new ChampInchangeJson(c.Libelle, c.Valeur))]);
    }
}

/// <summary><c>PageResult&lt;AuditEntry&gt;</c>.</summary>
public sealed record PageAuditJson(IReadOnlyList<EntreeAuditJson> Items, int Total, int Page, int TaillePage)
{
    public static PageAuditJson Depuis(PageAudit p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new([.. p.Entrees.Select(EntreeAuditJson.Depuis)], p.Total, p.Page, p.Taille);
    }
}
