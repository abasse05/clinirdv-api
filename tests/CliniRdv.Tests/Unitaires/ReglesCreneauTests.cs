using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Créneau demandé (lib/regles-creneau.ts) : grille, ordre des refus, bornes, chevauchement, propositions.</summary>
public class ReglesCreneauTests
{
    // Lundi 7 décembre 2026, 09h20 à Abidjan (UTC+0), « maintenant » de la démo du front.
    private static readonly DateTimeOffset Maintenant = Lundi7(9, 20);

    private static DateTimeOffset Lundi7(int heure, int minute = 0) => new(2026, 12, 7, heure, minute, 0, TimeSpan.Zero);

    private static Medecin Medecin(bool actif = true, int duree = 30) => new()
    {
        Nom = "N’Guessan",
        Prenoms = "Paul",
        Specialite = "Médecine générale",
        DureeCreneau = duree,
        Actif = actif,
        // Lundi 08h00-12h00 et 14h00-17h00, mardi 08h00-12h00, samedi 08h00-12h00.
        Horaires = [new(1, new(8, 0), new(12, 0)), new(1, new(14, 0), new(17, 0)), new(2, new(8, 0), new(12, 0)), new(6, new(8, 0), new(12, 0))],
    };

    private static Rdv Rdv(Guid medecinId, DateTimeOffset debut, int minutes = 30, StatutRdv statut = StatutRdv.Planifie, Guid? patientId = null) => new()
    {
        MedecinId = medecinId,
        PatientId = patientId ?? Guid.CreateVersion7(),
        Debut = debut,
        Fin = debut.AddMinutes(minutes),
        Motif = "Consultation",
        Statut = statut,
        CreePar = "Yapi Adjoua",
    };

    [Fact]
    public void Grille_du_lundi_deux_plages_sans_la_pause()
    {
        var grille = ReglesCreneau.GrilleDuJour(Medecin(), new DateOnly(2026, 12, 7));
        Assert.Equal(14, grille.Count);
        Assert.Equal(Lundi7(8), grille[0]);
        Assert.Equal(Lundi7(11, 30), grille[7]);   // finit pile à 12h00
        Assert.Equal(Lundi7(14), grille[8]);       // rien pendant la pause
        Assert.Equal(Lundi7(16, 30), grille[^1]);
    }

    [Fact]
    public void Grille_alignee_sur_la_duree_a_partir_du_debut_de_plage()
    {
        var grille = ReglesCreneau.GrilleDuJour(Medecin(duree: 45), new DateOnly(2026, 12, 8));
        Assert.Equal([8 * 60, 8 * 60 + 45, 9 * 60 + 30, 10 * 60 + 15, 11 * 60], grille.Select(d => d.Hour * 60 + d.Minute));
    }

    [Fact]
    public void Grille_vide_le_dimanche_un_jour_sans_plage_ou_pour_un_medecin_inactif()
    {
        Assert.Empty(ReglesCreneau.GrilleDuJour(Medecin(), new DateOnly(2026, 12, 13)));
        Assert.Empty(ReglesCreneau.GrilleDuJour(Medecin(), new DateOnly(2026, 12, 9)));
        Assert.Empty(ReglesCreneau.GrilleDuJour(Medecin(actif: false), new DateOnly(2026, 12, 7)));
    }

    [Fact]
    public void Fin_debut_plus_la_duree_du_medecin() =>
        Assert.Equal(Lundi7(10, 45), ReglesCreneau.Fin(Medecin(duree: 45), Lundi7(10)));

    [Fact]
    public void Creneau_valide() => Assert.Null(ReglesCreneau.Refus(Medecin(), Lundi7(9, 30), Maintenant));

    [Fact]
    public void Medecin_inactif_passe_avant_tout_autre_refus() =>
        Assert.Equal(RaisonRefus.MedecinInactif, ReglesCreneau.Refus(Medecin(actif: false), Lundi7(7), Maintenant));

    [Fact]
    public void Un_creneau_qui_commence_maintenant_est_deja_passe()
    {
        Assert.Equal(RaisonRefus.CreneauPasse, ReglesCreneau.Refus(Medecin(), Lundi7(9, 30), Lundi7(9, 30)));
        Assert.Null(ReglesCreneau.Refus(Medecin(), Lundi7(9, 30), Lundi7(9, 30).AddTicks(-1)));
    }

    [Fact]
    public void Passe_avant_hors_horaires() =>
        Assert.Equal(RaisonRefus.CreneauPasse, ReglesCreneau.Refus(Medecin(), Lundi7(9, 7), Maintenant));

    [Fact]
    public void Dimanche_avant_trop_loin_et_hors_horaires()
    {
        Assert.Equal(RaisonRefus.CreneauDimanche, ReglesCreneau.Refus(Medecin(), new DateTimeOffset(2026, 12, 13, 9, 0, 0, TimeSpan.Zero), Maintenant));
        Assert.Equal(RaisonRefus.CreneauDimanche, ReglesCreneau.Refus(Medecin(), new DateTimeOffset(2027, 6, 6, 3, 0, 0, TimeSpan.Zero), Maintenant));
    }

    [Fact]
    public void Le_90e_jour_est_permis_le_91e_refuse()
    {
        // Mardi 8 décembre 2026 : le 90ᵉ jour est le lundi 8 mars 2027, le 91ᵉ le mardi 9 mars.
        var maintenant = new DateTimeOffset(2026, 12, 8, 23, 59, 0, TimeSpan.Zero);
        Assert.Equal(new DateOnly(2027, 3, 8), ReglesCreneau.DernierJourReservable(new DateOnly(2026, 12, 8)));
        Assert.Null(ReglesCreneau.Refus(Medecin(), new DateTimeOffset(2027, 3, 8, 16, 30, 0, TimeSpan.Zero), maintenant));
        Assert.Equal(RaisonRefus.CreneauTropLoin, ReglesCreneau.Refus(Medecin(), new DateTimeOffset(2027, 3, 9, 8, 0, 0, TimeSpan.Zero), maintenant));
    }

    [Fact]
    public void Trop_loin_avant_hors_horaires() =>
        Assert.Equal(RaisonRefus.CreneauTropLoin, ReglesCreneau.Refus(Medecin(), new DateTimeOffset(2027, 3, 9, 3, 7, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero)));

    [Theory]
    [InlineData(9, 15)]   // pas aligné sur la grille
    [InlineData(12, 0)]   // pause
    [InlineData(11, 45)]  // finirait après la plage
    [InlineData(17, 0)]   // après la dernière plage
    [InlineData(7, 30)]   // avant la première plage, mais à venir (demain)
    public void Hors_horaires(int heure, int minute)
    {
        var mardi = new DateTimeOffset(2026, 12, 8, heure, minute, 0, TimeSpan.Zero);
        Assert.Equal(RaisonRefus.CreneauHorsHoraires, ReglesCreneau.Refus(Medecin(), mardi, Maintenant));
    }

    [Fact]
    public void Hors_horaires_un_jour_sans_plage() =>
        Assert.Equal(RaisonRefus.CreneauHorsHoraires, ReglesCreneau.Refus(Medecin(), new DateTimeOffset(2026, 12, 9, 9, 0, 0, TimeSpan.Zero), Maintenant));

    [Fact]
    public void Deux_rdv_bout_a_bout_ne_se_chevauchent_pas()
    {
        var medecin = Guid.CreateVersion7();
        var rdv = Rdv(medecin, Lundi7(10));
        Assert.False(ReglesCreneau.Chevauche(rdv, Lundi7(10, 30), Lundi7(11)));
        Assert.False(ReglesCreneau.Chevauche(rdv, Lundi7(9, 30), Lundi7(10)));
        Assert.True(ReglesCreneau.Chevauche(rdv, Lundi7(10, 29), Lundi7(10, 59)));
        Assert.True(ReglesCreneau.Chevauche(rdv, Lundi7(9, 45), Lundi7(10, 1)));
        Assert.True(ReglesCreneau.Chevauche(rdv, Lundi7(9), Lundi7(12)));
    }

    [Fact]
    public void Occupation_du_medecin_hors_annules_autres_medecins_et_rdv_deplace()
    {
        var medecin = Guid.CreateVersion7();
        var deplace = Rdv(medecin, Lundi7(10));
        var annule = Rdv(medecin, Lundi7(10), statut: StatutRdv.Annule);
        var confrere = Rdv(Guid.CreateVersion7(), Lundi7(10));
        Rdv[] rdvs = [annule, confrere, deplace];
        Assert.Same(deplace, ReglesCreneau.RdvSurCreneau(medecin, Lundi7(10, 15), Lundi7(10, 45), rdvs));
        Assert.Null(ReglesCreneau.RdvSurCreneau(medecin, Lundi7(10, 15), Lundi7(10, 45), rdvs, saufId: deplace.Id));
        var honore = Rdv(medecin, Lundi7(8), statut: StatutRdv.Honore);
        Assert.Same(honore, ReglesCreneau.RdvSurCreneau(medecin, Lundi7(8), Lundi7(8, 30), [honore]));
    }

    [Fact]
    public void Occupation_du_patient_avec_n_importe_quel_medecin()
    {
        var patient = Guid.CreateVersion7();
        var ailleurs = Rdv(Guid.CreateVersion7(), Lundi7(10), patientId: patient);
        var annule = Rdv(Guid.CreateVersion7(), Lundi7(11), patientId: patient, statut: StatutRdv.Annule);
        Assert.Same(ailleurs, ReglesCreneau.RdvDuPatientSurCreneau(patient, Lundi7(10, 15), Lundi7(10, 45), [annule, ailleurs]));
        Assert.Null(ReglesCreneau.RdvDuPatientSurCreneau(patient, Lundi7(11), Lundi7(11, 30), [annule, ailleurs]));
        Assert.Null(ReglesCreneau.RdvDuPatientSurCreneau(patient, Lundi7(10, 15), Lundi7(10, 45), [ailleurs], saufId: ailleurs.Id));
    }

    [Fact]
    public void Creneaux_du_jour_libres_ou_pris_passes_compris()
    {
        var medecin = Medecin();
        var creneaux = ReglesCreneau.CreneauxDuJour(medecin, new DateOnly(2026, 12, 7),
            [Rdv(medecin.Id, Lundi7(8)), Rdv(medecin.Id, Lundi7(9, 30), statut: StatutRdv.Annule), Rdv(medecin.Id, Lundi7(10, 15))]);
        Assert.Equal(14, creneaux.Count);
        Assert.Equal(new Creneau(Lundi7(8), Lundi7(8, 30), false), creneaux[0]);
        Assert.True(creneaux[3].Disponible);    // 09h30 : RDV annulé
        Assert.False(creneaux[4].Disponible);   // 10h00 : chevauché par 10h15
        Assert.False(creneaux[5].Disponible);   // 10h30 : chevauché par 10h15 – 10h45
        Assert.True(creneaux[6].Disponible);
    }

    [Fact]
    public void Prochains_libres_apres_le_creneau_pris_dans_la_journee()
    {
        var medecin = Medecin();
        var proposes = ReglesCreneau.ProchainsLibres(medecin, Lundi7(9, 30), [Rdv(medecin.Id, Lundi7(9, 30))], Maintenant);
        Assert.Equal([Lundi7(10), Lundi7(10, 30), Lundi7(11)], proposes.Select(c => c.Debut));
        Assert.All(proposes, c => Assert.True(c.Disponible));
    }

    [Fact]
    public void Prochains_libres_jamais_passes_et_sautent_la_pause()
    {
        var medecin = Medecin();
        var depuisLeMatin = ReglesCreneau.ProchainsLibres(medecin, Lundi7(8), [], Maintenant);
        Assert.Equal(Lundi7(9, 30), depuisLeMatin[0].Debut);
        var finDeMatinee = ReglesCreneau.ProchainsLibres(medecin, Lundi7(11, 30), [Rdv(medecin.Id, Lundi7(11, 30))], Maintenant);
        Assert.Equal([Lundi7(14), Lundi7(14, 30), Lundi7(15)], finDeMatinee.Select(c => c.Debut));
    }

    [Fact]
    public void Prochains_libres_sautent_le_dimanche_et_passent_au_jour_suivant()
    {
        var medecin = Medecin();
        var samedi = new DateTimeOffset(2026, 12, 12, 11, 30, 0, TimeSpan.Zero);
        var proposes = ReglesCreneau.ProchainsLibres(medecin, samedi, [Rdv(medecin.Id, samedi)], Maintenant);
        Assert.Equal([Lundi7(8).AddDays(7), Lundi7(8, 30).AddDays(7), Lundi7(9).AddDays(7)], proposes.Select(c => c.Debut));
    }

    [Fact]
    public void Prochains_libres_bornes_par_au_et_par_le_90e_jour()
    {
        var medecin = Medecin();
        Assert.Equal(2, ReglesCreneau.ProchainsLibres(medecin, Lundi7(16), [], Maintenant, au: new DateOnly(2026, 12, 7)).Count);
        var maintenant = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
        var auBout = ReglesCreneau.ProchainsLibres(medecin, new DateTimeOffset(2027, 3, 8, 16, 0, 0, TimeSpan.Zero), [], maintenant);
        Assert.Equal(2, auBout.Count);   // 16h00 et 16h30 le 90ᵉ jour, rien le 91ᵉ
    }

    [Fact]
    public void Aucune_proposition_pour_un_medecin_inactif() =>
        Assert.Empty(ReglesCreneau.ProchainsLibres(Medecin(actif: false), Lundi7(10), [], Maintenant));
}
