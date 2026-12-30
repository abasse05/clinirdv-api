using CliniRdv.Api.Demarrage;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Demo;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// RDV de démo vivants : recalés au démarrage quand <c>Demo__Activer=true</c>, puis à chaque changement de semaine
/// (commande <c>reinitialiser-demo</c>). Base à part : la démo y sème ses comptes, ses fiches et ses dossiers, sans
/// gêner <see cref="SeedDemoTests"/> qui attend une base commune sans démo.
/// </summary>
public sealed class ReinitialisationDemoTests(FabriqueDemo api) : IClassFixture<FabriqueDemo>
{
    private async Task<ResultatReinitialisationDemo> ReinitialiserAsync(bool forcer = false)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReinitialisationDemo>().ExecuterAsync(forcer, TestContext.Current.CancellationToken);
    }

    private Task<List<Rdv>> RdvDemoAsync() =>
        api.AvecBaseAsync(db => db.RendezVous.AsNoTracking().Where(r => ReinitialisationDemo.IdsRdv.Contains(r.Id)).ToListAsync());

    /// <summary>Statuts en accord avec l'heure : aucun Planifié fini, aucun Honoré ou Absent à venir, annulés intacts.</summary>
    private void VerifierStatuts(List<Rdv> rdvs)
    {
        var maintenant = api.Horloge.GetUtcNow();
        Assert.All(rdvs, r =>
        {
            var ligne = ReinitialisationDemo.Lignes.Single(l => ReinitialisationDemo.IdRdv(l.Id) == r.Id);
            if (ligne.Statut == StatutRdv.Annule)
            {
                Assert.Equal((StatutRdv.Annule, ligne.MotifAnnulation), (r.Statut, r.MotifAnnulation));
                return;
            }
            Assert.NotEqual(StatutRdv.Annule, r.Statut);
            Assert.Equal(r.Fin > maintenant, r.Statut == StatutRdv.Planifie);
            Assert.Null(r.ArriveLe);
            Assert.True(r.CreeLe <= maintenant);
        });
    }

    /// <summary>Un seul test pour tout le parcours : l'horloge de la fabrique n'avance que dans un sens.</summary>
    [Fact]
    public async Task Recalee_au_demarrage_idempotente_puis_recalee_la_semaine_suivante_sans_toucher_aux_rdv_utilisateurs()
    {
        // 1. Au démarrage de l'API (première utilisation de la fabrique) : seed, puis recalage sur la semaine courante.
        var lignes = ReinitialisationDemo.Lignes;
        Assert.Equal(381, lignes.Count);
        var rdvs = await RdvDemoAsync();
        Assert.Equal(lignes.Count, rdvs.Count);
        var decalage = ReglesDemo.Decalage(api.Horloge.GetUtcNow());
        Assert.All(rdvs, r => Assert.Equal(lignes.Single(l => ReinitialisationDemo.IdRdv(l.Id) == r.Id).Debut + decalage, r.Debut));
        VerifierStatuts(rdvs);

        // 2. Idempotente dans la semaine : rien n'est réécrit (les versions ne bougent pas).
        Assert.Equal(new ResultatReinitialisationDemo.DejaCalee(lignes.Count), await ReinitialiserAsync());
        Assert.Equal(rdvs.ToDictionary(r => r.Id, r => r.Version), (await RdvDemoAsync()).ToDictionary(r => r.Id, r => r.Version));

        // 3. Un RDV d'utilisateur sur le créneau qu'un RDV de démo occupera la semaine suivante, et un RDV d'utilisateur
        //    ailleurs ; un changement de statut mémorisé sur un RDV de démo.
        var cible = lignes.First(l => l.Statut != StatutRdv.Annule && !lignes.Any(a => a.Medecin == l.Medecin && a.Statut != StatutRdv.Annule
            && a.Debut < l.Fin.AddDays(7) && a.Fin > l.Debut.AddDays(7)));
        var semaineSuivante = decalage + TimeSpan.FromDays(7);
        var patient = Patient.Creer(new DonneesPatient("Gnagne", "Brice", Sexe.Homme, new DateOnly(1985, 4, 2), PatientsDeTest.Telephone(), null),
            "Compte de test", api.Horloge.GetUtcNow());
        var gene = new Rdv
        {
            PatientId = patient.Id,
            MedecinId = ReinitialisationDemo.IdMedecin(cible.Medecin),
            Debut = cible.Debut + semaineSuivante,
            Fin = cible.Fin + semaineSuivante,
            Motif = "RDV d'un visiteur",
            CreePar = "Visiteur",
            CreeLe = api.Horloge.GetUtcNow(),
        };
        var ailleurs = new Rdv
        {
            PatientId = patient.Id,
            MedecinId = SeedDemo.IdKambire,
            Debut = new DateTimeOffset(2030, 1, 7, 7, 0, 0, TimeSpan.Zero),
            Fin = new DateTimeOffset(2030, 1, 7, 7, 30, 0, TimeSpan.Zero),
            Motif = "Hors de la fenêtre de démo",
            CreePar = "Visiteur",
            CreeLe = api.Horloge.GetUtcNow(),
        };
        var demoHonore = rdvs.First(r => r.Statut == StatutRdv.Honore);
        await api.AvecBaseAsync(async db =>
        {
            db.Patients.Add(patient);
            db.RendezVous.AddRange(gene, ailleurs);
            db.ChangementsStatutRdv.Add(new ChangementStatutRdv
            {
                RendezVousId = demoHonore.Id,
                AuteurId = await db.Utilisateurs.Select(u => u.Id).FirstAsync(),
                FaitLe = api.Horloge.GetUtcNow(),
                StatutAvant = StatutRdv.Planifie,
                VersionApres = demoHonore.Version,
            });
            await db.SaveChangesAsync();
        });

        // 4. La semaine suivante : recalage d'une semaine, le RDV de démo gêné est sauté, ceux des utilisateurs restent.
        api.Horloge.Advance(TimeSpan.FromDays(7));
        var resultat = Assert.IsType<ResultatReinitialisationDemo.Reinitialisee>(await ReinitialiserAsync());
        Assert.Equal(ReglesDemo.Lundi(JourClinique.Jour(api.Horloge.GetUtcNow())), resultat.Lundi);
        Assert.True(resultat.Sautes >= 1);
        Assert.Equal(lignes.Count, resultat.Crees + resultat.Sautes);
        rdvs = await RdvDemoAsync();
        Assert.Equal(resultat.Crees, rdvs.Count);
        Assert.DoesNotContain(rdvs, r => r.Id == ReinitialisationDemo.IdRdv(cible.Id));
        Assert.All(rdvs, r => Assert.Equal(lignes.Single(l => ReinitialisationDemo.IdRdv(l.Id) == r.Id).Debut + semaineSuivante, r.Debut));
        VerifierStatuts(rdvs);
        var utilisateurs = await api.AvecBaseAsync(db => db.RendezVous.AsNoTracking().Where(r => r.PatientId == patient.Id).ToListAsync());
        Assert.Equal([(gene.Id, gene.Debut, gene.Version), (ailleurs.Id, ailleurs.Debut, ailleurs.Version)],
            utilisateurs.OrderBy(r => r.Debut).Select(r => (r.Id, r.Debut, r.Version)));
        Assert.False(await api.AvecBaseAsync(db => db.ChangementsStatutRdv.AnyAsync(c => ReinitialisationDemo.IdsRdv.Contains(c.RendezVousId))));

        // 5. Puis de nouveau calée ; --forcer recrée quand même.
        Assert.Equal(new ResultatReinitialisationDemo.DejaCalee(resultat.Crees), await ReinitialiserAsync());
        Assert.IsType<ResultatReinitialisationDemo.Reinitialisee>(await ReinitialiserAsync(forcer: true));
    }

    [Fact]
    public void Compte_rendu_de_la_commande()
    {
        Assert.Equal(0, Commandes.CompteRendu(new ResultatReinitialisationDemo.DejaCalee(381)).Code);
        var (code, message) = Commandes.CompteRendu(new ResultatReinitialisationDemo.Reinitialisee(380, 1, new DateOnly(2026, 12, 28)));
        Assert.Equal((0, "RDV de démo recréés : 380, semaine du 2026-12-28 ; sautés (créneau d'un utilisateur) : 1."), (code, message));
        Assert.Equal(1, Commandes.CompteRendu(new ResultatReinitialisationDemo.DonneesAbsentes()).Code);
    }
}

/// <summary>Sans <c>Demo__Activer</c> : la réinitialisation est refusée, et rien n'est écrit (base commune).</summary>
public sealed class ReinitialisationDemoRefuseeTests(FabriqueApi api) : IClassFixture<FabriqueApi>
{
    [Fact]
    public async Task Refusee_quand_la_demo_n_est_pas_activee()
    {
        await using var scope = api.Services.CreateAsyncScope();
        var resultat = await scope.ServiceProvider.GetRequiredService<ReinitialisationDemo>().ExecuterAsync(forcer: true, TestContext.Current.CancellationToken);
        Assert.IsType<ResultatReinitialisationDemo.DemoInactive>(resultat);
        Assert.Equal((1, "Réinitialisation refusée : Demo__Activer n'est pas activé (Demo__Activer=true pour une démo)."), Commandes.CompteRendu(resultat));
        Assert.False(await api.AvecBaseAsync(db => db.RendezVous.AnyAsync(r => ReinitialisationDemo.IdsRdv.Contains(r.Id))));
    }
}

/// <summary>
/// L'API avec <c>Demo__Activer=true</c>, sur sa propre base (créée et supprimée avec la fabrique) : au démarrage, seed de
/// démonstration et recalage des RDV de démo, comme en environnement Demo.
/// </summary>
public class FabriqueDemo : FabriqueApi, IAsyncLifetime
{
    private readonly BaseDeDonneesTests _base;

    public FabriqueDemo() : this(new BaseDeDonneesTests()) { }

    private FabriqueDemo(BaseDeDonneesTests bd) : base(bd) => _base = bd;

    public ValueTask InitializeAsync() => _base.InitializeAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Demo:Activer", "true");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _base.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
