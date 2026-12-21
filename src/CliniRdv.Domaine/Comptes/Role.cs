namespace CliniRdv.Domaine.Comptes;

/// <summary>Rôle d'un compte. Sérialisé en chaîne, sans accent (<c>Secretaire</c>, <c>Medecin</c>, <c>Admin</c>).</summary>
public enum Role
{
    Secretaire,
    Medecin,
    Admin,
}
