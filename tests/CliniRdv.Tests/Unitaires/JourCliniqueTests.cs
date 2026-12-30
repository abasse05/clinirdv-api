using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Jours sur lesquels on calcule une plage : les années 1 et 9999 débordent aux limites de <see cref="DateOnly"/>.</summary>
public sealed class JourCliniqueTests
{
    [Theory]
    [InlineData("0001-01-01", false)]
    [InlineData("0001-12-31", false)]
    [InlineData("0002-01-01", true)]
    [InlineData("2026-12-30", true)]
    [InlineData("9998-12-31", true)]
    [InlineData("9999-01-01", false)]
    [InlineData("9999-12-31", false)]
    [InlineData("2026-02-30", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Jour_calculable_de_l_an_2_a_l_an_9998(string? valeur, bool attendu) =>
        Assert.Equal(attendu, JourClinique.EssayerLireJourCalculable(valeur, out _));
}
