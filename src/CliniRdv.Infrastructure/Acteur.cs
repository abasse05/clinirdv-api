using CliniRdv.Domaine.Comptes;

namespace CliniRdv.Infrastructure;

/// <summary>
/// Utilisateur qui fait la requête, tel que l'a établi le jeton d'accès (session déjà revérifiée en base). Les services
/// en déduisent les droits (périmètre d'un médecin) et l'auteur des entrées du journal.
/// </summary>
public sealed record Acteur(Guid Id, Role Role, string AdresseIp);
