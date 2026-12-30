using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

public sealed class ReglesStatistiquesTests
{
    private const string PlageObligatoire = "Les paramètres « du » et « au » sont obligatoires, au format AAAA-MM-JJ.";
    private const string DateObligatoire = "Le paramètre « date » est obligatoire avec « periode », au format AAAA-MM-JJ.";
    private const string PeriodeInconnue = "Le paramètre « periode » doit valoir jour, semaine ou mois.";
    private const string FormesMelees = "Utilisez soit « periode » et « date », soit « du » et « au », pas les deux.";

    private static PlageJours Plage(string du, string au) => new(DateOnly.Parse(du, null), DateOnly.Parse(au, null));

    [Theory]
    [InlineData("jour", "2026-12-07", "2026-12-07", "2026-12-07")]
    [InlineData("jour", "2026-12-13", "2026-12-13", "2026-12-13")]       // dimanche accepté
    [InlineData("semaine", "2026-12-07", "2026-12-07", "2026-12-12")]    // lundi
    [InlineData("semaine", "2026-12-12", "2026-12-07", "2026-12-12")]    // samedi
    [InlineData("semaine", "2026-12-13", "2026-12-07", "2026-12-12")]    // dimanche : semaine qu'il termine
    [InlineData("semaine", "2027-01-01", "2026-12-28", "2027-01-02")]    // à cheval sur deux années
    [InlineData("mois", "2026-12-07", "2026-12-01", "2026-12-31")]
    [InlineData("mois", "2028-02-29", "2028-02-01", "2028-02-29")]
    public void Periode_qui_contient_la_date(string periode, string date, string du, string au) =>
        Assert.Equal((Plage(du, au), null), ReglesStatistiques.LireDemande(periode, date, null, null));

    [Theory]
    [InlineData(null, null, null, null, PlageObligatoire)]
    [InlineData(null, null, "2026-12-07", null, PlageObligatoire)]
    [InlineData(null, null, "2026-02-30", "2026-03-01", PlageObligatoire)]
    [InlineData(null, null, "2026-12-12", "2026-12-07", "La date « du » doit précéder ou égaler la date « au ».")]
    [InlineData(null, null, "2026-12-01", "2027-01-01", "La période demandée dépasse 31 jours.")]
    [InlineData("annee", "2026-12-07", null, null, PeriodeInconnue)]
    [InlineData("Jour", "2026-12-07", null, null, PeriodeInconnue)]
    [InlineData("", "2026-12-07", null, null, PeriodeInconnue)]
    [InlineData(null, "2026-12-07", null, null, PeriodeInconnue)]
    [InlineData("jour", null, null, null, DateObligatoire)]
    [InlineData("jour", "2026-02-30", null, null, DateObligatoire)]
    [InlineData("annee", "x", "2026-12-07", null, FormesMelees)]         // les formes mêlées passent avant tout
    [InlineData("jour", "0001-01-01", null, null, DateObligatoire)]      // le calcul déborderait du calendrier
    [InlineData("mois", "9999-12-31", null, null, DateObligatoire)]
    [InlineData(null, null, "9999-12-31", "9999-12-31", PlageObligatoire)]
    public void Demande_refusee(string? periode, string? date, string? du, string? au, string message) =>
        Assert.Equal((null, message), ReglesStatistiques.LireDemande(periode, date, du, au));

    [Fact]
    public void Trente_et_un_jours_acceptes_et_dates_extremes_calculables()
    {
        Assert.Equal(31, ReglesStatistiques.LireDemande(null, null, "2026-12-01", "2026-12-31").Plage!.Jours);
        foreach (var (periode, date) in new[] { ("mois", "0002-01-01"), ("semaine", "0002-01-01"), ("mois", "9998-12-31"), ("semaine", "9998-12-31") })
        {
            var plage = ReglesStatistiques.LireDemande(periode, date, null, null).Plage!;
            Assert.True(ReglesStatistiques.Precedente(plage).Au < plage.Du);
            Assert.True(JourClinique.Minuit(plage.Au.AddDays(1)) > JourClinique.Minuit(plage.Du));
        }
    }

    [Theory]
    [InlineData("2026-12-07", "2026-12-07", "2026-11-30", "2026-11-30")]  // jour → J−7
    [InlineData("2026-12-07", "2026-12-12", "2026-11-30", "2026-12-05")]  // semaine → semaine précédente
    [InlineData("2026-12-01", "2026-12-31", "2026-11-01", "2026-11-30")]  // mois complet → mois précédent
    [InlineData("2027-01-01", "2027-01-31", "2026-12-01", "2026-12-31")]
    [InlineData("2026-12-01", "2026-12-07", "2026-11-24", "2026-11-30")]  // 7 jours → 1 semaine
    [InlineData("2026-12-01", "2026-12-08", "2026-11-17", "2026-11-24")]  // 8 jours → 2 semaines
    [InlineData("2026-12-01", "2026-12-30", "2026-10-27", "2026-11-25")]  // mois incomplet : 30 jours → 5 semaines
    public void Periode_de_comparaison(string du, string au, string precedentDu, string precedentAu) =>
        Assert.Equal(Plage(precedentDu, precedentAu), ReglesStatistiques.Precedente(Plage(du, au)));

    [Fact]
    public void Par_jour_sans_dimanche_jours_vides_compris()
    {
        var jours = ReglesStatistiques.ParJour(Plage("2026-12-11", "2026-12-14"), new Dictionary<DateOnly, int> { [new(2026, 12, 12)] = 3 });
        Assert.Equal([new(new(2026, 12, 11), 0), new(new(2026, 12, 12), 3), new(new(2026, 12, 14), 0)], jours);
        Assert.Empty(ReglesStatistiques.ParJour(Plage("2026-12-13", "2026-12-13"), new Dictionary<DateOnly, int>()));
    }

    [Fact]
    public void Par_heure_de_08h_a_16h_elargie_si_un_rdv_tombe_en_dehors()
    {
        var vide = ReglesStatistiques.ParHeure(new Dictionary<int, int>());
        Assert.Equal((9, "08:00", "16:00", 0), (vide.Count, vide[0].Heure, vide[^1].Heure, vide.Sum(h => h.Total)));
        var large = ReglesStatistiques.ParHeure(new Dictionary<int, int> { [6] = 1, [9] = 2, [18] = 4 });
        Assert.Equal((13, "06:00", "18:00", 7), (large.Count, large[0].Heure, large[^1].Heure, large.Sum(h => h.Total)));
    }

    [Theory]
    [InlineData("En congé", "2026-12-14", "En congé jusqu’au lundi 14 décembre")]
    [InlineData("  Formation ", null, "Formation")]
    [InlineData(null, null, "Inactif")]
    [InlineData(" ", "2026-12-01", "Inactif jusqu’au mardi 1 décembre")]  // « 1 » et non « 1er », comme Intl côté front
    public void Libelle_d_inactivite(string? motif, string? retour, string attendu) =>
        Assert.Equal(attendu, FormatMedecin.LibelleInactivite(motif, retour is null ? null : DateOnly.Parse(retour, null)));
}
