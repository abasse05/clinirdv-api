using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Horaires d'une fiche médecin : mêmes règles et messages que <c>validerHoraires</c> (lib/medecins.test.ts).</summary>
public class ReglesHorairesTests
{
    private static PlageSaisie P(int jour, string debut, string fin) => new(jour, debut, fin);

    private static string? ErreurLundi(string debut, string fin, int duree = 30) =>
        ReglesHoraires.Valider([P(1, debut, fin)], duree).Jours.GetValueOrDefault(1);

    [Fact]
    public void Valide_trie_par_jour_puis_debut()
    {
        var r = ReglesHoraires.Valider([P(3, "14:00", "17:00"), P(1, "14:00", "16:00"), P(1, "08:00", "12:00")], 30);
        Assert.True(r.Ok);
        Assert.Equal(
            [new PlageHoraire(1, new(8, 0), new(12, 0)), new PlageHoraire(1, new(14, 0), new(16, 0)), new PlageHoraire(3, new(14, 0), new(17, 0))],
            r.Horaires);
    }

    [Fact]
    public void Aucune_plage_est_valide() => Assert.True(ReglesHoraires.Valider([], 30).Ok);

    [Theory]
    [InlineData("06:00", "21:00", null)]
    [InlineData("05:55", "12:00", "Lundi : les consultations ont lieu entre 06h et 21h.")]
    [InlineData("08:00", "21:05", "Lundi : les consultations ont lieu entre 06h et 21h.")]
    [InlineData("08:05", "12:00", null)]
    [InlineData("08:03", "12:00", "Lundi : les heures vont de 5 en 5 minutes.")]
    [InlineData("8:00", "12:00", "Lundi : heure invalide (format hh:mm).")]
    [InlineData("24:00", "12:00", "Lundi : heure invalide (format hh:mm).")]
    [InlineData("08:60", "12:00", "Lundi : heure invalide (format hh:mm).")]
    [InlineData("١٢:٠٠", "13:00", "Lundi : heure invalide (format hh:mm).")]
    [InlineData("12:00", "12:00", "Lundi : la fin doit suivre le début.")]
    [InlineData("12:00", "08:00", "Lundi : la fin doit suivre le début.")]
    public void Bornes_pas_format_et_ordre(string debut, string fin, string? attendu) => Assert.Equal(attendu, ErreurLundi(debut, fin));

    [Fact]
    public void Une_plage_contient_au_moins_un_creneau()
    {
        Assert.Null(ErreurLundi("08:00", "08:45", 45));
        Assert.Equal("Lundi : une plage doit contenir au moins un créneau de 45 min.", ErreurLundi("08:00", "08:40", 45));
        // Durée invalide (0) : la règle est sautée, comme côté front.
        Assert.Null(ErreurLundi("08:00", "08:05", 0));
    }

    [Fact]
    public void Deux_plages_au_plus_par_jour()
    {
        var r = ReglesHoraires.Valider([P(2, "08:00", "09:00"), P(2, "10:00", "11:00"), P(2, "12:00", "13:00")], 30);
        Assert.Equal("Mardi : deux plages au plus (matin et après-midi).", r.Erreur);
    }

    [Fact]
    public void Chevauchement_et_plages_bout_a_bout()
    {
        Assert.Equal("Lundi : les deux plages se chevauchent.",
            ReglesHoraires.Valider([P(1, "08:00", "12:30"), P(1, "12:00", "17:00")], 30).Erreur);
        Assert.Equal("Lundi : aucune pause entre les deux plages : réunissez-les en une seule.",
            ReglesHoraires.Valider([P(1, "08:00", "12:00"), P(1, "12:00", "17:00")], 30).Erreur);
        Assert.True(ReglesHoraires.Valider([P(1, "08:00", "12:00"), P(1, "12:05", "17:00")], 30).Ok);
    }

    [Fact]
    public void Un_message_par_jour_et_le_premier_jour_en_erreur_resume()
    {
        var r = ReglesHoraires.Valider([P(5, "12:00", "08:00"), P(3, "08:03", "12:00"), P(1, "08:00", "12:00")], 30);
        Assert.Equal("Mercredi : les heures vont de 5 en 5 minutes.", r.Erreur);
        Assert.Equal([3, 5], r.Jours.Keys.Order());
        Assert.Equal("Vendredi : la fin doit suivre le début.", r.Jours[5]);
    }

    [Fact]
    public void Pas_une_liste_ou_plus_de_douze_plages()
    {
        Assert.Equal("Horaires invalides.", ReglesHoraires.Valider(null, 30).Erreur);
        var treize = Enumerable.Range(0, 13).Select(_ => P(1, "08:00", "09:00")).ToList();
        Assert.Equal("Horaires invalides.", ReglesHoraires.Valider(treize, 30).Erreur);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(null)]
    public void Plage_mal_formee(int? jour) =>
        Assert.Equal(ReglesHoraires.MessagePlageMalFormee, ReglesHoraires.Valider([new PlageSaisie(jour, "08:00", "12:00")], 30).Erreur);

    [Fact]
    public void Heure_absente_mal_formee() =>
        Assert.Equal(ReglesHoraires.MessagePlageMalFormee, ReglesHoraires.Valider([new PlageSaisie(1, "08:00", null)], 30).Erreur);
}
