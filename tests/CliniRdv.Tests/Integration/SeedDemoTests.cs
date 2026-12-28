using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Demo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CliniRdv.Tests.Integration;

/// <summary>Données de démonstration : mêmes comptes que le front, idempotent.</summary>
public sealed class SeedDemoTests(FabriqueSeed api) : IClassFixture<FabriqueSeed>
{
    private async Task<ResultatSeed> SemerAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SeedDemo>().ExecuterAsync();
    }

    [Fact]
    public async Task Cree_les_dix_comptes_les_six_medecins_et_les_35_patients_du_front_une_seule_fois()
    {
        Assert.Equal(new ResultatSeed(10, 6, 35), await SemerAsync());
        Assert.Equal(new ResultatSeed(0, 0, 0), await SemerAsync());

        var comptes = await api.AvecBaseAsync(db => db.Utilisateurs.AsNoTracking()
            .Where(u => u.Email.EndsWith("@lespalmiers.ci")).ToListAsync());
        Assert.Equal(10, comptes.Count);
        Assert.Equal(3, comptes.Count(c => c.Role == Role.Secretaire && c.Actif));
        Assert.False(comptes.Single(c => c.Email == "p.assi@lespalmiers.ci").Actif);
        var kone = comptes.Single(c => c.Email == SeedDemo.EmailTemporaire);
        Assert.True(kone.DoitChangerMotDePasse);
        Assert.NotNull(kone.TemporaireExpireLe);

        using var client = api.Client();
        var admin = await client.ConnecterAsync("s.kouadio@lespalmiers.ci", SeedDemo.MotDePasseDemo);
        Assert.Equal("Admin", admin.Utilisateur.Role);
        Assert.Equal("Kouadio Serge", admin.Utilisateur.NomComplet);
        var temporaire = await client.ConnecterAsync(SeedDemo.EmailTemporaire, SeedDemo.MotDePasseTemporaireDemo);
        Assert.True(temporaire.DoitChangerMotDePasse);

        await VerifierMedecinsAsync();
        await VerifierPatientsAsync();
    }

    /// <summary>Les 35 dossiers du front : identifiants et numéros fixes, saisies valides, séquence placée après P-00712.</summary>
    private async Task VerifierPatientsAsync()
    {
        var patients = await api.AvecBaseAsync(db => db.Patients.AsNoTracking()
            .Where(p => p.Numero <= 712 && p.CreePar == SeedDemo.AuteurPatientsDemo).ToListAsync());
        Assert.Equal(35, patients.Count);
        var kouassi = patients.Single(p => p.Id == SeedDemo.IdPatient(412));
        Assert.Equal(("P-00412", "Kouassi", "Aya", "+2250708123456", "Cocody Angré, 8ᵉ tranche, Abidjan"),
            (kouassi.NumeroDossier, kouassi.Nom, kouassi.Prenoms, kouassi.Telephone, kouassi.Adresse));
        Assert.Equal(new DateOnly(1981, 3, 14), kouassi.DateNaissance);
        Assert.Equal(SeedDemo.AuteurPatientsDemo, kouassi.CreePar);
        Assert.Equal(" nguessan kouassi affoue marie laure", patients.Single(p => p.Numero == 711).Recherche);
        Assert.Equal(7, patients.Count(p => p.CreeLe >= new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)));
        Assert.All(patients, p => Assert.Equal(SeedDemo.IdPatient(p.Numero), p.Id));

        // Chaque dossier respecte les règles de saisie (au 7 décembre 2026).
        foreach (var p in patients)
        {
            var saisie = new Dictionary<string, ValeurSaisie>
            {
                ["nom"] = ValeurSaisie.Chaine(p.Nom),
                ["prenoms"] = ValeurSaisie.Chaine(p.Prenoms),
                ["sexe"] = ValeurSaisie.Chaine(p.Sexe.ToString()),
                ["dateNaissance"] = ValeurSaisie.Chaine(p.DateNaissance.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
                ["telephone"] = ValeurSaisie.Chaine(p.Telephone),
            };
            if (p.Adresse is not null) saisie["adresse"] = ValeurSaisie.Chaine(p.Adresse);
            var (donnees, erreurs) = ReglesPatients.Valider(saisie, new DateOnly(2026, 12, 7));
            Assert.True(erreurs.Count == 0, $"{p.NumeroDossier} : {string.Join(", ", erreurs.Select(e => e.Message))}");
            Assert.Equal(p.Donnees(), donnees);
        }

        // Après le seed, un nouveau dossier prend un numéro au-delà des numéros du front.
        var nouveau = await PatientsDeTest.CreerAsync(api, "Zadi", "Hervé");
        Assert.True(nouveau.Numero > 712, $"numéro {nouveau.Numero}");
    }

    /// <summary>Les six fiches du front, rattachées aux comptes (dans le même test : le seed n'est créé qu'une fois par base).</summary>
    private async Task VerifierMedecinsAsync()
    {
        var medecins = await api.AvecBaseAsync(db => db.Medecins.AsNoTracking()
            .Where(m => SeedDemoIds.Contains(m.Id)).ToListAsync());
        Assert.Equal(6, medecins.Count);
        var ehui = medecins.Single(m => m.Id == SeedDemo.IdEhui);
        Assert.False(ehui.Actif);
        Assert.Equal("En congé", ehui.MotifInactivite);
        Assert.Equal(new DateOnly(2026, 12, 14), ehui.DateRetour);
        Assert.Equal(10, medecins.Single(m => m.Id == SeedDemo.IdNGuessan).Horaires.Count);

        var liens = await api.AvecBaseAsync(db => db.Utilisateurs.AsNoTracking()
            .Where(u => u.MedecinId != null && SeedDemoIds.Contains(u.MedecinId.Value))
            .ToDictionaryAsync(u => u.Email, u => u.MedecinId!.Value));
        Assert.Equal(5, liens.Count);
        Assert.Equal(SeedDemo.IdKone, liens[SeedDemo.EmailTemporaire]);
        Assert.Equal(SeedDemo.IdEhui, liens["c.ehui@lespalmiers.ci"]);
        Assert.DoesNotContain(SeedDemo.IdKambire, liens.Values);

        // Chaque fiche du seed respecte les règles de saisie (sauf la date de retour, déjà passée).
        foreach (var m in medecins)
        {
            var saisie = new SaisieMedecin(m.Nom, m.Prenoms, m.Specialite, m.DureeCreneau, m.Actif,
                [.. m.Horaires.Select(p => new PlageSaisie(p.Jour, ReglesHoraires.Ecrire(p.Debut), ReglesHoraires.Ecrire(p.Fin)))], m.MotifInactivite, null);
            Assert.True(ReglesMedecin.Valider(saisie, new DateOnly(2026, 12, 1)).Ok, m.Nom);
        }
    }

    private static readonly Guid[] SeedDemoIds =
        [SeedDemo.IdNGuessan, SeedDemo.IdKone, SeedDemo.IdBamba, SeedDemo.IdYao, SeedDemo.IdKambire, SeedDemo.IdEhui];
}

public sealed class FabriqueSeed(BaseDeDonneesTests bd) : FabriqueApi(bd);
