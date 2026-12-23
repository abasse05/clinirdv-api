using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Tests.Unitaires;

/// <summary>RDV à reprogrammer (lib/medecins.ts) : prêtes pour le lot Rendez-vous, testées dès maintenant.</summary>
public class ReglesReprogrammationTests
{
    private static readonly Guid Medecin = Guid.CreateVersion7();
    // Lundi 21 décembre 2026, 07h00 à Abidjan (UTC+0).
    private static readonly DateTimeOffset Maintenant = new(2026, 12, 21, 7, 0, 0, TimeSpan.Zero);
    private static readonly PlageHoraire[] Matin = [new(1, new(8, 0), new(12, 0))];

    private static RdvPlanifie Rdv(DateTimeOffset debut, int minutes = 30, StatutRdv statut = StatutRdv.Planifie, Guid? medecin = null) =>
        new(Guid.CreateVersion7(), medecin ?? Medecin, debut, debut.AddMinutes(minutes), "Consultation", statut,
            new PatientContact(Guid.CreateVersion7(), "Kouassi", "Aya", "+2250708123456"));

    private static DateTimeOffset Lundi(int heure, int minute = 0) => new(2026, 12, 28, heure, minute, 0, TimeSpan.Zero);

    private static DonneesMedecin Donnees(bool actif, params PlageHoraire[] horaires) =>
        new("Koné", "Mariam", "Pédiatrie", 30, horaires, actif, actif ? null : "En congé", null);

    [Theory]
    [InlineData(8, 0, 30, true)]    // début de plage
    [InlineData(11, 30, 30, true)]  // finit pile à 12h00
    [InlineData(11, 31, 30, false)] // une minute au-delà
    [InlineData(7, 55, 30, false)]  // commence avant la plage
    public void Tient_entierement_dans_une_plage(int heure, int minute, int duree, bool attendu) =>
        Assert.Equal(attendu, ReglesReprogrammation.DansHoraires(Matin, Lundi(heure, minute), Lundi(heure, minute).AddMinutes(duree)));

    [Fact]
    public void Dimanche_et_autre_jour_hors_horaires()
    {
        var dimanche = new DateTimeOffset(2026, 12, 27, 9, 0, 0, TimeSpan.Zero);
        Assert.False(ReglesReprogrammation.DansHoraires(Matin, dimanche, dimanche.AddMinutes(30)));
        var mardi = Lundi(9).AddDays(1);
        Assert.False(ReglesReprogrammation.DansHoraires(Matin, mardi, mardi.AddMinutes(30)));
    }

    [Fact]
    public void Seuls_les_planifies_a_venir_du_medecin_hors_horaires_tries_par_debut()
    {
        var horsTard = Rdv(Lundi(14));
        var horsTot = Rdv(Lundi(7));
        var dedans = Rdv(Lundi(9));
        var annule = Rdv(Lundi(15), statut: StatutRdv.Annule);
        var commence = Rdv(Maintenant);
        var confrere = Rdv(Lundi(16), medecin: Guid.CreateVersion7());
        var liste = ReglesReprogrammation.AReprogrammer(Medecin, true, Matin, [horsTard, dedans, annule, commence, confrere, horsTot], Maintenant);
        Assert.Equal([horsTot.Id, horsTard.Id], liste.Select(r => r.Id));
    }

    [Fact]
    public void Medecin_inactif_tous_ses_rdv_a_venir()
    {
        var dedans = Rdv(Lundi(9));
        Assert.Equal([dedans.Id], ReglesReprogrammation.AReprogrammer(Medecin, false, Matin, [dedans], Maintenant).Select(r => r.Id));
    }

    [Fact]
    public void Seuls_les_nouveaux_concernes_demandent_une_confirmation()
    {
        var dejaHors = Rdv(Lundi(14));
        var bientotHors = Rdv(Lundi(11, 30));
        var resteDedans = Rdv(Lundi(9));
        var avant = Donnees(true, Matin);
        var apres = Donnees(true, new PlageHoraire(1, new(8, 0), new(11, 0)));
        var nouveaux = ReglesReprogrammation.NouveauxAReprogrammer(Medecin, avant, apres, [dejaHors, bientotHors, resteDedans], Maintenant);
        Assert.Equal([bientotHors.Id], nouveaux.Select(r => r.Id));

        // Déjà inactif : changer le motif ne redemande rien.
        Assert.Empty(ReglesReprogrammation.NouveauxAReprogrammer(Medecin, Donnees(false, Matin), Donnees(false), [resteDedans], Maintenant));
    }

    [Fact]
    public void Confirmation_complete_exigee_identifiants_sans_casse()
    {
        var a = Rdv(Lundi(14));
        var b = Rdv(Lundi(15));
        Assert.True(ReglesReprogrammation.Confirmee([a, b], [b.Id.ToString().ToUpperInvariant(), a.Id.ToString(), "autre"]));
        Assert.False(ReglesReprogrammation.Confirmee([a, b], [a.Id.ToString()]));
        Assert.True(ReglesReprogrammation.Confirmee([], []));
    }

    [Theory]
    [InlineData("r-123_ABC", true)]
    [InlineData("", false)]
    [InlineData("r 1", false)]
    [InlineData("é", false)]
    public void Identifiants_confirmes(string id, bool attendu) => Assert.Equal(attendu, ReglesReprogrammation.IdentifiantValide(id));

    [Fact]
    public void Identifiant_de_64_et_65_caracteres()
    {
        Assert.True(ReglesReprogrammation.IdentifiantValide(new string('a', 64)));
        Assert.False(ReglesReprogrammation.IdentifiantValide(new string('a', 65)));
        Assert.Equal(500, ReglesReprogrammation.ConfirmesMax);
    }

    [Fact]
    public void Phrase_du_409_accordee()
    {
        Assert.Equal("1 rendez-vous planifié à venir sort des nouveaux horaires. Aucun ne sera annulé : confirmez pour les signaler « à reprogrammer ».",
            ReglesReprogrammation.Detail(1, desactivation: false));
        Assert.Equal("3 rendez-vous planifiés à venir avec ce médecin. Aucun ne sera annulé : confirmez pour les signaler « à reprogrammer ».",
            ReglesReprogrammation.Detail(3, desactivation: true));
    }
}
