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

    /// <summary>
    /// Violation d'une contrainte d'exclusion (SQLSTATE 23P01) : deux RDV qui se chevauchent pour le même médecin ou le
    /// même patient. Renvoie le nom de la contrainte, ou <c>null</c> pour toute autre erreur.
    /// </summary>
    public static string? ViolationExclusion(DbUpdateException exception) =>
        exception?.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation } pg ? pg.ConstraintName : null;

    /// <summary>
    /// Course entre deux réservations, que la base a tranchée : violation d'une contrainte d'exclusion (23P01) ou
    /// interblocage (40P01). L'interblocage est propre aux contraintes d'exclusion : deux insertions simultanées qui se
    /// chevauchent attendent chacune la ligne, pas encore validée, de l'autre ; PostgreSQL détecte le cycle et abandonne
    /// l'une des deux. Dans les deux cas, recommencer sur une transaction neuve relit l'état validé et répond proprement.
    /// L'erreur peut arriver enveloppée (<see cref="DbUpdateException"/>, et pour 40P01, réputée transitoire, une
    /// <see cref="InvalidOperationException"/> de la stratégie d'exécution de Npgsql) : on la cherche dans la chaîne.
    /// </summary>
    public static bool EstCourseReservation(Exception exception)
    {
        for (var e = exception; e is not null; e = e.InnerException)
            if (e is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation or PostgresErrorCodes.DeadlockDetected })
                return true;
        return false;
    }

    public static bool EstViolationUnicite(DbUpdateException exception, string index) =>
        exception?.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && pg.ConstraintName == index;
}
