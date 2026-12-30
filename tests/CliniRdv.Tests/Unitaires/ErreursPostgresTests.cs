using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Course de réservation tranchée par la base : 23P01 ou 40P01, même enveloppés.</summary>
public class ErreursPostgresTests
{
    private static PostgresException Pg(string sqlState) => new("erreur", "ERROR", "ERROR", sqlState);

    [Fact]
    public void Exclusion_et_interblocage_sont_des_courses_meme_enveloppes()
    {
        Assert.True(ErreursPostgres.EstCourseReservation(new DbUpdateException("x", Pg(PostgresErrorCodes.ExclusionViolation))));
        Assert.True(ErreursPostgres.EstCourseReservation(new InvalidOperationException("transitoire",
            new DbUpdateException("x", Pg(PostgresErrorCodes.DeadlockDetected)))));
    }

    [Fact]
    public void Les_autres_erreurs_n_en_sont_pas()
    {
        Assert.False(ErreursPostgres.EstCourseReservation(new DbUpdateException("x", Pg(PostgresErrorCodes.UniqueViolation))));
        Assert.False(ErreursPostgres.EstCourseReservation(new InvalidOperationException("autre")));
    }
}
