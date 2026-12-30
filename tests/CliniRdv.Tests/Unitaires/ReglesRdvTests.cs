using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Machine à états du RDV (lib/regles-rdv.ts) : statut, annulation, arrivée, restauration, reprogrammation.</summary>
public class ReglesRdvTests
{
    private static readonly DateTimeOffset Debut = new(2026, 12, 7, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Auteur = Guid.CreateVersion7();

    private static Rdv Rdv(StatutRdv statut = StatutRdv.Planifie, bool arrive = false, uint version = 42) => new()
    {
        PatientId = Guid.CreateVersion7(),
        MedecinId = Guid.CreateVersion7(),
        Debut = Debut,
        Fin = Debut.AddMinutes(30),
        Motif = "Consultation",
        Statut = statut,
        MotifAnnulation = statut == StatutRdv.Annule ? MotifAnnulation.DemandePatient : null,
        ArriveLe = arrive ? Debut.AddMinutes(-10) : null,
        CreePar = "Yapi Adjoua",
        Version = version,
    };

    private static ChangementStatutRdv Changement(Rdv rdv, Guid auteur, DateTimeOffset faitLe) => new()
    {
        RendezVousId = rdv.Id,
        AuteurId = auteur,
        FaitLe = faitLe,
        StatutAvant = StatutRdv.Planifie,
        VersionApres = rdv.Version,
    };

    [Theory]
    [InlineData(StatutRdv.Honore)]
    [InlineData(StatutRdv.Absent)]
    [InlineData(StatutRdv.Annule)]
    public void Seul_un_rdv_planifie_change_de_statut(StatutRdv actuel)
    {
        Assert.Equal(RaisonRefus.StatutNonPlanifie, ReglesRdv.RefusStatut(Rdv(actuel), StatutRdv.Honore, Debut.AddHours(1)));
        Assert.Equal(RaisonRefus.StatutNonPlanifie, ReglesRdv.RefusStatut(Rdv(actuel), StatutRdv.Absent, Debut.AddHours(1)));
    }

    [Fact]
    public void Honore_des_le_debut_ou_plus_tot_si_le_patient_est_arrive()
    {
        Assert.Equal(RaisonRefus.PasCommence, ReglesRdv.RefusStatut(Rdv(), StatutRdv.Honore, Debut.AddTicks(-1)));
        Assert.Null(ReglesRdv.RefusStatut(Rdv(), StatutRdv.Honore, Debut));
        Assert.Null(ReglesRdv.RefusStatut(Rdv(arrive: true), StatutRdv.Honore, Debut.AddMinutes(-5)));
        Assert.Null(ReglesRdv.RefusStatut(Rdv(), StatutRdv.Honore, Debut.AddDays(1)));   // régularisation du lendemain
    }

    [Fact]
    public void Absent_patient_non_arrive_et_rdv_commence()
    {
        Assert.Equal(RaisonRefus.PatientArrive, ReglesRdv.RefusStatut(Rdv(arrive: true), StatutRdv.Absent, Debut.AddMinutes(-5)));
        Assert.Equal(RaisonRefus.PatientArrive, ReglesRdv.RefusStatut(Rdv(arrive: true), StatutRdv.Absent, Debut.AddHours(1)));
        Assert.Equal(RaisonRefus.PasCommence, ReglesRdv.RefusStatut(Rdv(), StatutRdv.Absent, Debut.AddTicks(-1)));
        Assert.Null(ReglesRdv.RefusStatut(Rdv(), StatutRdv.Absent, Debut));
    }

    [Theory]
    [InlineData(StatutRdv.Planifie)]
    [InlineData(StatutRdv.Annule)]
    public void Le_changement_de_statut_n_accepte_que_honore_ou_absent(StatutRdv cible) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ReglesRdv.RefusStatut(Rdv(), cible, Debut));

    [Fact]
    public void Annulation_planifie_pas_termine_patient_non_arrive()
    {
        Assert.Equal(RaisonRefus.StatutNonPlanifie, ReglesRdv.RefusAnnulation(Rdv(StatutRdv.Annule), Debut));
        Assert.Equal(RaisonRefus.RdvTermine, ReglesRdv.RefusAnnulation(Rdv(), Debut.AddMinutes(30)));
        Assert.Equal(RaisonRefus.RdvTermine, ReglesRdv.RefusAnnulation(Rdv(arrive: true), Debut.AddMinutes(30)));   // terminé avant arrivé
        Assert.Equal(RaisonRefus.PatientArrive, ReglesRdv.RefusAnnulation(Rdv(arrive: true), Debut));
        Assert.Null(ReglesRdv.RefusAnnulation(Rdv(), Debut.AddMinutes(30).AddTicks(-1)));   // commencé mais pas fini
    }

    [Fact]
    public void Arrivee_le_jour_meme_une_seule_fois()
    {
        var jour = new DateOnly(2026, 12, 7);
        Assert.Equal(RaisonRefus.StatutNonPlanifie, ReglesRdv.RefusArrivee(Rdv(StatutRdv.Honore), true, jour));
        Assert.Equal(RaisonRefus.PasAujourdhui, ReglesRdv.RefusArrivee(Rdv(), true, jour.AddDays(-1)));
        Assert.Equal(RaisonRefus.PasAujourdhui, ReglesRdv.RefusArrivee(Rdv(arrive: true), false, jour.AddDays(1)));
        Assert.Equal(RaisonRefus.DejaArrive, ReglesRdv.RefusArrivee(Rdv(arrive: true), true, jour));
        Assert.Equal(RaisonRefus.NonArrive, ReglesRdv.RefusArrivee(Rdv(), false, jour));
        Assert.Null(ReglesRdv.RefusArrivee(Rdv(), true, jour));
        Assert.Null(ReglesRdv.RefusArrivee(Rdv(arrive: true), false, jour));
    }

    [Fact]
    public void Restauration_sans_changement_memorise_ou_rdv_modifie_depuis()
    {
        var rdv = Rdv(StatutRdv.Honore);
        Assert.Equal(RaisonRefus.AucunChangement, ReglesRdv.RefusRestauration(rdv, null, Auteur, Debut, false));
        Assert.Equal(RaisonRefus.AucunChangement, ReglesRdv.RefusRestauration(Rdv(), Changement(Rdv(), Auteur, Debut), Auteur, Debut, false));
        var perime = Changement(rdv, Auteur, Debut);
        perime.VersionApres = rdv.Version - 1;
        Assert.Equal(RaisonRefus.AucunChangement, ReglesRdv.RefusRestauration(rdv, perime, Auteur, Debut, false));
    }

    [Fact]
    public void Restauration_par_le_meme_auteur_dans_les_cinq_minutes_pile()
    {
        var rdv = Rdv(StatutRdv.Absent);
        var changement = Changement(rdv, Auteur, Debut);
        Assert.Null(ReglesRdv.RefusRestauration(rdv, changement, Auteur, Debut.AddMinutes(5), false));
        Assert.Equal(RaisonRefus.RestaurationExpiree, ReglesRdv.RefusRestauration(rdv, changement, Auteur, Debut.AddMinutes(5).AddTicks(1), false));
        // Autre auteur : refusé avant l'expiration.
        Assert.Equal(RaisonRefus.RestaurationAutreAuteur, ReglesRdv.RefusRestauration(rdv, changement, Guid.CreateVersion7(), Debut.AddHours(1), false));
    }

    [Fact]
    public void Restauration_d_une_annulation_refusee_si_le_creneau_est_repris()
    {
        var annule = Rdv(StatutRdv.Annule);
        Assert.Equal(RaisonRefus.CreneauRepris, ReglesRdv.RefusRestauration(annule, Changement(annule, Auteur, Debut), Auteur, Debut, true));
        var honore = Rdv(StatutRdv.Honore);
        Assert.Null(ReglesRdv.RefusRestauration(honore, Changement(honore, Auteur, Debut), Auteur, Debut, true));
        // Expirée avant créneau repris.
        Assert.Equal(RaisonRefus.RestaurationExpiree,
            ReglesRdv.RefusRestauration(annule, Changement(annule, Auteur, Debut), Auteur, Debut.AddMinutes(6), true));
    }

    [Fact]
    public void Reprogrammation_planifie_pas_commence_patient_non_arrive()
    {
        Assert.Equal(RaisonRefus.StatutNonPlanifie, ReglesRdv.RefusReprogrammation(Rdv(StatutRdv.Annule), Debut.AddHours(-1)));
        Assert.Equal(RaisonRefus.RdvCommence, ReglesRdv.RefusReprogrammation(Rdv(), Debut));
        Assert.Equal(RaisonRefus.RdvCommence, ReglesRdv.RefusReprogrammation(Rdv(arrive: true), Debut));   // commencé avant arrivé
        Assert.Equal(RaisonRefus.PatientArrive, ReglesRdv.RefusReprogrammation(Rdv(arrive: true), Debut.AddTicks(-1)));
        Assert.Null(ReglesRdv.RefusReprogrammation(Rdv(), Debut.AddTicks(-1)));
    }

    [Fact]
    public void Transitions_de_l_entite()
    {
        var rdv = Rdv(arrive: true);
        rdv.Terminer(StatutRdv.Honore);
        Assert.Equal(StatutRdv.Honore, rdv.Statut);
        Assert.NotNull(rdv.ArriveLe);   // l'arrivée n'est pas effacée
        Assert.Throws<ArgumentOutOfRangeException>(() => rdv.Terminer(StatutRdv.Annule));

        var annule = Rdv();
        var avant = ChangementStatutRdv.Avant(annule, Auteur, Debut);
        annule.Annuler(MotifAnnulation.MedecinIndisponible, "Congé", prevenirPatient: true);
        Assert.Equal((StatutRdv.Annule, MotifAnnulation.MedecinIndisponible, "Congé", true),
            (annule.Statut, annule.MotifAnnulation!.Value, annule.CommentaireAnnulation, annule.PrevenirPatient!.Value));
        annule.Restaurer(avant);
        Assert.Equal((StatutRdv.Planifie, (MotifAnnulation?)null, (string?)null, (bool?)null),
            (annule.Statut, annule.MotifAnnulation, annule.CommentaireAnnulation, annule.PrevenirPatient));
    }

    [Fact]
    public void Les_raisons_sont_celles_du_front_dans_le_meme_ordre()
    {
        string[] front =
        [
            "statut-non-planifie", "pas-commence", "patient-arrive", "rdv-termine",
            "aucun-changement", "restauration-autre-auteur", "restauration-expiree", "creneau-repris",
            "pas-aujourdhui", "deja-arrive", "non-arrive",
            "rdv-commence",
            "medecin-inactif", "creneau-passe", "creneau-dimanche", "creneau-trop-loin", "creneau-hors-horaires", "creneau-identique",
        ];
        Assert.Equal(front, RaisonRefus.Toutes.Select(r => r.Code));
        Assert.All(RaisonRefus.Toutes, r => Assert.EndsWith(".", r.Message, StringComparison.Ordinal));
    }
}
