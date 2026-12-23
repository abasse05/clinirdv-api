using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Validation d'une fiche médecin : mêmes règles, messages et ordre que <c>validerMedecin</c>.</summary>
public class ReglesMedecinTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 21);

    private static SaisieMedecin Valide(bool actif = true) => new("Koné", "Mariam", "Pédiatrie", 30, actif,
        [new PlageSaisie(1, "08:00", "12:00")], actif ? null : "En congé", null);

    private static Dictionary<string, string> Erreurs(SaisieMedecin s) =>
        ReglesMedecin.Valider(s, Aujourdhui).Erreurs.ToDictionary(e => e.Champ, e => e.Message);

    [Fact]
    public void Fiche_valide_nettoyee()
    {
        var r = ReglesMedecin.Valider(Valide() with { Nom = "Dr.  N’Guessan ", Prenoms = " Jean-Marc  Paul" }, Aujourdhui);
        Assert.True(r.Ok);
        Assert.Equal("N’Guessan", r.Donnees!.Nom);
        Assert.Equal("Jean-Marc Paul", r.Donnees.Prenoms);
    }

    [Fact]
    public void Dr_retire_sans_tenir_compte_de_la_casse()
    {
        Assert.Equal("Koné", ReglesMedecin.Valider(Valide() with { Nom = "dr Koné" }, Aujourdhui).Donnees!.Nom);
        // « Dr » seul n'est pas suivi d'un espace : c'est un nom.
        Assert.Equal("Dr", ReglesMedecin.Valider(Valide() with { Nom = "Dr" }, Aujourdhui).Donnees!.Nom);
    }

    [Fact]
    public void Longueurs_maximales_exactes()
    {
        Assert.True(ReglesMedecin.Valider(Valide() with { Nom = new string('a', 80) }, Aujourdhui).Ok);
        Assert.Equal("80 caractères au plus.", Erreurs(Valide() with { Nom = new string('a', 81) })["nom"]);
        Assert.Equal("120 caractères au plus.", Erreurs(Valide() with { Prenoms = new string('a', 121) })["prenoms"]);
        Assert.Equal("60 caractères au plus.", Erreurs(Valide() with { Specialite = new string('a', 61) })["specialite"]);
        Assert.Equal("60 caractères au plus.", Erreurs(Valide(actif: false) with { MotifInactivite = new string('a', 61) })["motifInactivite"]);
    }

    [Fact]
    public void Champs_obligatoires_et_caracteres_permis()
    {
        var e = Erreurs(new SaisieMedecin(null, "  ", null, null, null, null, null, null));
        Assert.Equal(["nom", "prenoms", "specialite", "dureeCreneau", "actif", "horaires"], e.Keys);
        Assert.Equal("Le nom est obligatoire.", e["nom"]);
        Assert.Equal("Les prénoms est obligatoire.", e["prenoms"]);
        Assert.Equal("La spécialité est obligatoire.", e["specialite"]);
        Assert.Equal("Choisissez une durée parmi 10, 15, 20, 30, 45, 60 minutes.", e["dureeCreneau"]);
        Assert.Equal("Indiquez si le médecin est actif.", e["actif"]);
        Assert.Equal("Horaires invalides.", e["horaires"]);
        Assert.Equal("Lettres, espaces, apostrophes et traits d’union uniquement.", Erreurs(Valide() with { Nom = "Koné2" })["nom"]);
        // La spécialité accepte tout texte.
        Assert.True(ReglesMedecin.Valider(Valide() with { Specialite = "O.R.L. (adultes)" }, Aujourdhui).Ok);
    }

    [Theory]
    [InlineData(25)]
    [InlineData(0)]
    public void Duree_hors_liste(int duree) => Assert.Contains("dureeCreneau", Erreurs(Valide() with { DureeCreneau = duree }).Keys);

    [Fact]
    public void Actif_sans_plage_refuse_inactif_sans_plage_accepte()
    {
        Assert.Equal("Un médecin actif consulte au moins une demi-journée par semaine.", Erreurs(Valide() with { Horaires = [] })["horaires"]);
        Assert.True(ReglesMedecin.Valider(Valide(actif: false) with { Horaires = [] }, Aujourdhui).Ok);
    }

    [Fact]
    public void Inactif_motif_obligatoire_horaires_gardes()
    {
        Assert.Equal("Le motif est obligatoire.", Erreurs(Valide(actif: false) with { MotifInactivite = " " })["motifInactivite"]);
        var r = ReglesMedecin.Valider(Valide(actif: false), Aujourdhui);
        Assert.Single(r.Donnees!.Horaires);
        Assert.Equal("En congé", r.Donnees.MotifInactivite);
    }

    [Theory]
    [InlineData("2026-12-21", "La date de retour doit être postérieure à aujourd’hui.")]
    [InlineData("2026-12-22", null)]
    [InlineData("2027-02-30", "Date invalide : utilisez le format jj/mm/aaaa.")]
    [InlineData("22/12/2026", "Date invalide : utilisez le format jj/mm/aaaa.")]
    [InlineData("123", "Date invalide : utilisez le format jj/mm/aaaa.")]
    [InlineData("", null)]
    public void Date_de_retour(string date, string? attendu) =>
        Assert.Equal(attendu, Erreurs(Valide(actif: false) with { DateRetour = date }).GetValueOrDefault("dateRetour"));

    [Fact]
    public void Actif_efface_motif_et_date_de_retour()
    {
        var r = ReglesMedecin.Valider(Valide() with { MotifInactivite = "En congé", DateRetour = "pas une date" }, Aujourdhui);
        Assert.True(r.Ok);
        Assert.Null(r.Donnees!.MotifInactivite);
        Assert.Null(r.Donnees.DateRetour);
    }

    [Fact]
    public void Ordre_des_erreurs_actif_avant_horaires_motif_puis_date()
    {
        var e = Erreurs(new SaisieMedecin("Koné", "Mariam", "Pédiatrie", 30, false, [new PlageSaisie(1, "12:00", "08:00")], null, "hier"));
        Assert.Equal(["horaires", "motifInactivite", "dateRetour"], e.Keys);
    }
}
