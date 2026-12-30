using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

public sealed class ReglesAuditTests
{
    private const string Utilisateur = "« utilisateur » doit être un identifiant de compte.";
    private const string Type = "« type » doit valoir Connexion, ConnexionRefusee, Creation, Modification, Annulation, Compte, Conflit.";
    private const string Ensemble = "« du » et « au » vont ensemble.";
    private const string Dates = "« du » et « au » doivent être des dates AAAA-MM-JJ.";

    [Fact]
    public void Sans_parametre_aucun_filtre() =>
        Assert.Equal((new FiltreAudit(null, null, null), null), ReglesAudit.LireFiltres(null, null, null, null));

    [Fact]
    public void Filtres_cumules()
    {
        var id = Guid.NewGuid();
        var (filtre, erreur) = ReglesAudit.LireFiltres(id.ToString(), "Compte", "2026-12-01", "2026-12-07");
        Assert.Null(erreur);
        Assert.Equal(new FiltreAudit(id, TypeAudit.Compte, new PlageJours(new(2026, 12, 1), new(2026, 12, 7))), filtre);
    }

    [Theory]
    [InlineData("u ya", "Suppression", "x", null, Utilisateur)]          // premier refus : l'utilisateur
    [InlineData("", null, null, null, Utilisateur)]
    [InlineData(null, "Suppression", "x", null, Type)]                   // puis le type
    [InlineData(null, "creation", null, null, Type)]
    [InlineData(null, "2", null, null, Type)]                            // valeur numérique de l'énumération
    [InlineData(null, "Creation, Compte", null, null, Type)]
    [InlineData(null, "", null, null, Type)]
    [InlineData(null, null, "2026-12-01", null, Ensemble)]
    [InlineData(null, null, null, "2026-12-01", Ensemble)]
    [InlineData(null, null, "2026-02-30", "2026-03-01", Dates)]
    [InlineData(null, null, "07/12/2026", "2026-12-07", Dates)]
    [InlineData(null, null, "9999-12-31", "9999-12-31", Dates)]
    [InlineData(null, null, "2026-12-07", "2026-12-01", "« du » doit précéder ou égaler « au ».")]
    [InlineData(null, null, "2026-01-01", "2027-01-02", "La période couvre au plus 366 jours.")]
    public void Filtre_refuse(string? utilisateur, string? type, string? du, string? au, string message) =>
        Assert.Equal((null, message), ReglesAudit.LireFiltres(utilisateur, type, du, au));

    [Fact]
    public void Trois_cent_soixante_six_jours_acceptes() =>
        Assert.Equal(366, ReglesAudit.LireFiltres(null, null, "2028-01-01", "2028-12-31").Filtre!.Plage!.Jours);
}
