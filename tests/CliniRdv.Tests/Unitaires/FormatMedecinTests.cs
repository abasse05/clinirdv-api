using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Textes du journal pour les fiches médecins : mêmes chaînes que lib/medecins.ts et lib/format.ts.</summary>
public class FormatMedecinTests
{
    private static PlageHoraire[] Plages(int[] jours, params (int, int, int, int)[] plages) =>
        [.. jours.SelectMany(j => plages.Select(p => new PlageHoraire(j, new(p.Item1, p.Item2), new(p.Item3, p.Item4))))];

    private static DonneesMedecin Donnees(PlageHoraire[] horaires, bool actif = true, DateOnly? retour = null) =>
        new("Koné", "Mariam", "Pédiatrie", 30, horaires, actif, actif ? null : "En congé", retour);

    [Theory]
    [InlineData(new[] { 1, 2, 3, 4, 5 }, "Lun – ven")]
    [InlineData(new[] { 1, 3, 5 }, "Lun, mer, ven")]
    [InlineData(new[] { 5, 1, 2, 3 }, "Lun – mer, ven")]
    [InlineData(new[] { 1, 2 }, "Lun, mar")]
    public void Jours_en_suites(int[] jours, string attendu) => Assert.Equal(attendu, FormatMedecin.Jours(jours));

    [Fact]
    public void Resume_des_horaires_regroupe_les_jours_identiques()
    {
        var ng = Plages([1], (8, 0, 12, 0), (14, 0, 16, 0)).Concat(Plages([2, 3, 4, 5], (8, 0, 12, 0), (14, 0, 17, 0))).ToArray();
        Assert.Equal("Lun · 08h–12h, 14h–16h ; mar – ven · 08h–12h, 14h–17h", FormatMedecin.ResumeHoraires(ng));
        Assert.Equal("Lun – sam · 08h–12h", FormatMedecin.ResumeHoraires(Plages([1, 2, 3, 4, 5, 6], (8, 0, 12, 0))));
        Assert.Equal("Lun, jeu · 08h30–17h", FormatMedecin.ResumeHoraires(Plages([4, 1], (8, 30, 17, 0))));
        Assert.Equal("Aucun horaire", FormatMedecin.ResumeHoraires([]));
    }

    [Fact]
    public void Creation_chaque_champ_renseigne_est_un_changement()
    {
        var (changements, inchanges) = FormatMedecin.Diff(null, Donnees(Plages([1], (8, 0, 12, 0))));
        Assert.Equal(["nom", "prenoms", "specialite", "dureeCreneau", "horaires", "actif"], changements.Select(c => c.Champ));
        Assert.Empty(inchanges);
        Assert.Equal("30 min", changements[3].Apres);
        Assert.Equal("Lun · 08h–12h", changements[4].Apres);
        Assert.Equal("Actif", changements[5].Apres);
    }

    [Fact]
    public void Modification_avant_apres_et_inchanges()
    {
        var avant = Donnees(Plages([1], (8, 0, 12, 0)));
        var apres = Donnees(Plages([1], (8, 0, 12, 0)), actif: false, retour: new DateOnly(2027, 1, 4));
        var (changements, inchanges) = FormatMedecin.Diff(avant, apres);
        Assert.Equal(["actif", "motifInactivite", "dateRetour"], changements.Select(c => c.Champ));
        Assert.Equal(("Actif", "Inactif"), (changements[0].Avant, changements[0].Apres));
        Assert.Equal("04/01/2027", changements[2].Apres);
        Assert.Equal(["Nom", "Prénoms", "Spécialité", "Durée de créneau", "Horaires"], inchanges.Select(i => i.Libelle));
    }

    [Fact]
    public void Horaires_identiques_dans_un_autre_ordre_inchanges()
    {
        var a = Plages([1, 3], (8, 0, 12, 0));
        var (changements, _) = FormatMedecin.Diff(Donnees(a), Donnees([.. a.Reverse()]));
        Assert.Empty(changements);
    }

    [Fact]
    public void Libelles_du_journal()
    {
        Assert.Equal("Dr Koné Mariam · Pédiatrie", FormatMedecin.LibelleAudit("Koné", "Mariam", "Pédiatrie"));
        Assert.Equal("Modification de fiche médecin", FormatMedecin.ActionAudit(false, 0));
        Assert.Equal("Modification de fiche médecin · 2 RDV à reprogrammer (confirmé)", FormatMedecin.ActionAudit(false, 2));
        var rdv = new RdvPlanifie(Guid.CreateVersion7(), Guid.CreateVersion7(), new DateTimeOffset(2026, 12, 8, 16, 30, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 8, 17, 0, 0, TimeSpan.Zero), "Suivi", StatutRdv.Planifie,
            new PatientContact(Guid.CreateVersion7(), "Kouassi", "Aya", "+2250708123456"));
        var ligne = FormatMedecin.LigneRdvConfirmes([rdv, rdv]);
        Assert.Equal("RDV à reprogrammer (confirmé)", ligne.Libelle);
        Assert.Equal("mar. 8 déc. 16h30 · Kouassi Aya ; mar. 8 déc. 16h30 · Kouassi Aya", ligne.Apres);
    }
}
