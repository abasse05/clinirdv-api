using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CliniRdv.Infrastructure.Persistance;

/// <summary>
/// Erreurs PostgreSQL attendues. Les contrôles « e-mail déjà pris » et « fiche déjà rattachée » sont faits avant
/// l'écriture, mais deux requêtes simultanées peuvent les passer toutes les deux : l'index unique tranche, et l'on
/// reconnaît ici la violation (code SQLSTATE 23505) pour répondre le même 409 que le contrôle.
/// </summary>
public static class ErreursPostgres
{
    public const string IndexEmailUtilisateur = "ix_utilisateurs_email";
    public const string IndexMedecinUtilisateur = "ix_utilisateurs_medecin_id";

    public static bool EstViolationUnicite(DbUpdateException exception, string index) =>
        exception?.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && pg.ConstraintName == index;
}
