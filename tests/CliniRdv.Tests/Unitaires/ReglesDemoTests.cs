using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Recalage des RDV de démo sur la semaine courante, et libellés des RDV dans le journal.</summary>
public class ReglesDemoTests
{
    private static DateTimeOffset Instant(int annee, int mois, int jour, int heure = 0, int minute = 0) =>
        new(annee, mois, jour, heure, minute, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(2026, 12, 7, 2026, 12, 7)]    // lundi
    [InlineData(2026, 12, 12, 2026, 12, 7)]   // samedi
    [InlineData(2026, 12, 13, 2026, 12, 7)]   // dimanche : fin de la semaine
    [InlineData(2027, 1, 1, 2026, 12, 28)]    // à cheval sur deux années
    public void Lundi_de_la_semaine(int a, int m, int j, int la, int lm, int lj) =>
        Assert.Equal(new DateOnly(la, lm, lj), ReglesDemo.Lundi(new DateOnly(a, m, j)));

    [Fact]
    public void Decalage_par_semaines_entieres()
    {
        Assert.Equal(TimeSpan.Zero, ReglesDemo.Decalage(Instant(2026, 12, 7, 0, 0)));
        Assert.Equal(TimeSpan.Zero, ReglesDemo.Decalage(Instant(2026, 12, 13, 23, 59)));
        Assert.Equal(TimeSpan.FromDays(7), ReglesDemo.Decalage(Instant(2026, 12, 14)));
        Assert.Equal(TimeSpan.FromDays(21), ReglesDemo.Decalage(Instant(2026, 12, 28, 15)));
        Assert.Equal(TimeSpan.FromDays(-7), ReglesDemo.Decalage(Instant(2026, 12, 6, 23, 59)));
        Assert.Equal(0, ReglesDemo.Decalage(Instant(2027, 7, 15, 10)).TotalDays % 7);
    }

    [Fact]
    public void Les_annules_restent_annules()
    {
        Assert.Equal(StatutRdv.Annule, ReglesDemo.StatutRecale(StatutRdv.Annule, Instant(2026, 12, 1), Instant(2026, 12, 7), "r-x"));
        Assert.Equal(StatutRdv.Annule, ReglesDemo.StatutRecale(StatutRdv.Annule, Instant(2026, 12, 9), Instant(2026, 12, 7), "r-x"));
    }

    [Theory]
    [InlineData(StatutRdv.Planifie)]
    [InlineData(StatutRdv.Honore)]
    [InlineData(StatutRdv.Absent)]
    public void Un_rdv_pas_encore_fini_redevient_planifie(StatutRdv demo)
    {
        var maintenant = Instant(2026, 12, 7, 10, 0);
        Assert.Equal(StatutRdv.Planifie, ReglesDemo.StatutRecale(demo, maintenant.AddTicks(1), maintenant, "r-x"));
    }

    [Fact]
    public void Un_rdv_fini_encore_planifie_devient_honore_ou_absent_de_facon_deterministe()
    {
        var maintenant = Instant(2026, 12, 7, 10, 0);
        Assert.True(ReglesDemo.EstAbsent("d"));    // 100 % 10 == 0
        Assert.False(ReglesDemo.EstAbsent("e"));
        Assert.Equal(StatutRdv.Absent, ReglesDemo.StatutRecale(StatutRdv.Planifie, maintenant, maintenant, "d"));   // fin = maintenant : fini
        Assert.Equal(StatutRdv.Honore, ReglesDemo.StatutRecale(StatutRdv.Planifie, maintenant, maintenant, "e"));
        Assert.Equal(StatutRdv.Absent, ReglesDemo.StatutRecale(StatutRdv.Absent, maintenant.AddDays(-1), maintenant, "e"));
        Assert.Equal(StatutRdv.Honore, ReglesDemo.StatutRecale(StatutRdv.Honore, maintenant.AddDays(-1), maintenant, "d"));
    }

    [Fact]
    public void Libelles_du_journal()
    {
        var debut = Instant(2026, 12, 8, 10, 0);
        Assert.Equal("mar. 8 déc. 10h00", FormatRdv.LibelleCreneau(debut));
        Assert.Equal("10h00 – 10h30", FormatRdv.Plage(debut, debut.AddMinutes(30)));
        Assert.Equal("mar. 8 déc. 10h00 – 10h30", FormatRdv.Creneau(debut, debut.AddMinutes(30)));
        Assert.Equal("Kouassi Aya · mar. 8 déc. 10h00", FormatRdv.LibelleAudit("Kouassi", "Aya", debut));
        Assert.Equal("mar. 8 déc. 10h00 déjà pris · Dr N’Guessan Paul", FormatRdv.LibelleConflit(debut, "N’Guessan", "Paul"));
        Assert.Equal(["Planifié", "Honoré", "Annulé", "Absent"],
            new[] { StatutRdv.Planifie, StatutRdv.Honore, StatutRdv.Annule, StatutRdv.Absent }.Select(FormatRdv.Statut));
        Assert.Equal("Patient hospitalisé ailleurs", FormatRdv.Motif(MotifAnnulation.PatientHospitalise));
        Assert.Equal(("Oui", "Non"), (FormatRdv.OuiNon(true), FormatRdv.OuiNon(false)));
    }
}
