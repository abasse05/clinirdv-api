using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.Sessions;

namespace CliniRdv.Tests.Unitaires;

public class ReglesBlocageTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 7, 9, 0, 0, TimeSpan.Zero);

    private static TentativesConnexion Nouvelles() => new() { AdresseIp = "10.0.0.31", Email = "x@lespalmiers.ci" };

    [Fact]
    public void Quatre_echecs_ne_bloquent_pas_le_cinquieme_bloque_quinze_minutes()
    {
        var t = Nouvelles();
        for (var i = 1; i <= 4; i++)
        {
            var (rang, bloque) = ReglesBlocage.EnregistrerEchec(t, T0.AddMinutes(i));
            Assert.Equal(i, rang);
            Assert.False(bloque);
            Assert.Null(ReglesBlocage.AttenteRestante(t, T0.AddMinutes(i)));
        }
        var (rang5, bloque5) = ReglesBlocage.EnregistrerEchec(t, T0.AddMinutes(5));
        Assert.Equal(5, rang5);
        Assert.True(bloque5);
        Assert.Equal(TimeSpan.FromMinutes(15), ReglesBlocage.AttenteRestante(t, T0.AddMinutes(5)));
        Assert.Equal(0, t.NombreEchecs);
    }

    [Fact]
    public void Le_blocage_finit_pile_apres_quinze_minutes()
    {
        var t = Nouvelles();
        for (var i = 0; i < 5; i++) ReglesBlocage.EnregistrerEchec(t, T0);
        Assert.Equal(TimeSpan.FromSeconds(1), ReglesBlocage.AttenteRestante(t, T0.AddMinutes(15).AddSeconds(-1)));
        Assert.Null(ReglesBlocage.AttenteRestante(t, T0.AddMinutes(15)));
    }

    [Fact]
    public void Une_serie_plus_vieille_que_la_fenetre_repart_de_zero()
    {
        var t = Nouvelles();
        for (var i = 0; i < 4; i++) ReglesBlocage.EnregistrerEchec(t, T0);
        // 15 minutes pile après le premier échec : la fenêtre est close, la série recommence.
        var (rang, bloque) = ReglesBlocage.EnregistrerEchec(t, T0.AddMinutes(15));
        Assert.Equal(1, rang);
        Assert.False(bloque);
    }

    [Fact]
    public void Juste_avant_la_fin_de_la_fenetre_le_cinquieme_echec_bloque()
    {
        var t = Nouvelles();
        for (var i = 0; i < 4; i++) ReglesBlocage.EnregistrerEchec(t, T0);
        Assert.True(ReglesBlocage.EnregistrerEchec(t, T0.AddMinutes(15).AddTicks(-1)).Bloque);
    }

    [Theory]
    [InlineData(0.2, 1)]
    [InlineData(1, 1)]
    [InlineData(59.01, 60)]
    [InlineData(900, 900)]
    public void Retry_after_arrondi_a_la_seconde_superieure(double secondes, int attendu) =>
        Assert.Equal(attendu, ReglesBlocage.SecondesRetryAfter(TimeSpan.FromSeconds(secondes)));

    [Fact]
    public void Perimee_quand_ni_serie_ni_blocage()
    {
        var t = Nouvelles();
        ReglesBlocage.EnregistrerEchec(t, T0);
        Assert.False(ReglesBlocage.Perimee(t, T0.AddMinutes(14)));
        Assert.True(ReglesBlocage.Perimee(t, T0.AddMinutes(15)));
        for (var i = 0; i < 5; i++) ReglesBlocage.EnregistrerEchec(t, T0.AddMinutes(20));
        Assert.False(ReglesBlocage.Perimee(t, T0.AddMinutes(34)));
        Assert.True(ReglesBlocage.Perimee(t, T0.AddMinutes(35)));
    }
}
