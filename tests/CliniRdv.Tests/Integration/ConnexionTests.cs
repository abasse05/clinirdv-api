using System.Net;
using System.Text.Json;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Tests.Integration;

/// <summary>POST /auth/connexion (regles-auth.md § 1, 2, 4, 9).</summary>
public sealed class ConnexionTests(FabriqueConnexion api) : IClassFixture<FabriqueConnexion>
{
    [Fact]
    public async Task Connexion_reussie_renvoie_l_utilisateur_et_les_jetons()
    {
        var compte = await ComptesDeTest.CreerAsync(api, Role.Admin);
        using var client = api.Client();
        var session = await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);

        Assert.Equal(compte.Id, session.Utilisateur.Id);
        Assert.Equal("Compte de test", session.Utilisateur.NomComplet);
        Assert.Equal("Admin", session.Utilisateur.Role);
        Assert.False(session.DoitChangerMotDePasse);
        var maintenant = api.Horloge.GetUtcNow();
        Assert.Equal(maintenant.AddMinutes(15).ToUnixTimeSeconds(), session.Jetons.JetonAccesExpireLe.ToUnixTimeSeconds());
        Assert.Equal(maintenant.AddMinutes(30).ToUnixTimeSeconds(), session.Jetons.JetonRafraichissementExpireLe.ToUnixTimeSeconds());

        var enBase = await api.AvecBaseAsync(db => db.Utilisateurs.AsNoTracking().SingleAsync(u => u.Id == compte.Id));
        Assert.NotNull(enBase.DerniereConnexion);
    }

    [Fact]
    public async Task L_email_est_normalise_espaces_et_majuscules()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var client = api.Client();
        await client.ConnecterAsync($"  {compte.Email.ToUpperInvariant()} ", ComptesDeTest.MotDePasse);
    }

    [Fact]
    public async Task Le_401_est_identique_pour_inconnu_mauvais_mot_de_passe_desactive_et_temporaire_expire()
    {
        var actif = await ComptesDeTest.CreerAsync(api);
        var desactive = await ComptesDeTest.CreerAsync(api, actif: false);
        var expire = await ComptesDeTest.CreerAsync(api, temporaire: true, validiteTemporaire: TimeSpan.FromHours(-1));

        var corps = new List<string>();
        foreach (var (email, motDePasse) in new[]
        {
            ($"inconnu-{Guid.NewGuid():N}@tests.ci", ComptesDeTest.MotDePasse),
            (actif.Email, "Mauvais-mot-de-passe1"),
            (desactive.Email, ComptesDeTest.MotDePasse),
            (expire.Email, ComptesDeTest.Temporaire),
        })
        {
            using var client = api.Client();
            using var reponse = await client.ConnexionAsync(email, motDePasse);
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Unauthorized);
            Assert.Equal("Adresse e-mail ou mot de passe incorrect.", probleme.GetProperty("detail").GetString());
            corps.Add(SansTraceId(probleme));
        }
        Assert.Single(corps.Distinct());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"email\":\"a@b.ci\"}")]
    [InlineData("{\"email\":\"  \",\"motDePasse\":\"x\"}")]
    [InlineData("{\"email\":\"a@b.ci\",\"motDePasse\":\"\"}")]
    [InlineData("{\"email\":42,\"motDePasse\":\"x\"}")]
    public async Task Champs_absents_vides_ou_mal_types_donnent_un_400(string corps)
    {
        using var client = api.Client();
        using var reponse = await client.PostBrutAsync("/auth/connexion", corps);
        var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.BadRequest);
        Assert.Equal("Adresse e-mail et mot de passe sont obligatoires.", probleme.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Longueurs_maximales_320_et_256()
    {
        using var client = api.Client();
        using var emailTropLong = await client.ConnexionAsync(new string('a', 313) + "@test.ci", "x"); // 321 caractères
        Assert.Equal(HttpStatusCode.BadRequest, emailTropLong.StatusCode);
        using var motDePasseTropLong = await client.ConnexionAsync("a@test.ci", new string('x', 257));
        Assert.Equal(HttpStatusCode.BadRequest, motDePasseTropLong.StatusCode);
        using var auxBornes = await client.ConnexionAsync(new string('a', 312) + "@test.ci", new string('x', 256)); // 320 / 256 : aux bornes, accepté
        Assert.Equal(HttpStatusCode.Unauthorized, auxBornes.StatusCode);
    }

    [Fact]
    public async Task Mot_de_passe_temporaire_valide_annonce_le_changement_obligatoire()
    {
        var compte = await ComptesDeTest.CreerAsync(api, Role.Medecin, temporaire: true);
        using var client = api.Client();
        var session = await client.ConnecterAsync(compte.Email, ComptesDeTest.Temporaire);
        Assert.True(session.DoitChangerMotDePasse);
    }

    [Fact]
    public async Task Le_journal_garde_le_vrai_motif_sans_jamais_le_mot_de_passe()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        var inconnu = $"inconnu-{Guid.NewGuid():N}@tests.ci";
        var ip = FabriqueApi.NouvelleIp();
        using var client = api.Client(ip);
        (await client.ConnexionAsync(inconnu, "Secret-Inconnu-1")).Dispose();
        (await client.ConnexionAsync(compte.Email, "Secret-Faux-2")).Dispose();
        await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);

        var entrees = await api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking()
            .Where(e => e.AdresseIp == ip).OrderBy(e => e.Numero).ToListAsync());
        Assert.Collection(entrees,
            e =>
            {
                Assert.Equal(TypeAudit.ConnexionRefusee, e.Type);
                Assert.Null(e.UtilisateurId);
                Assert.Null(e.UtilisateurRole);
                Assert.Equal(inconnu, e.UtilisateurNom);
                Assert.Equal("Adresse inconnue · 1ʳᵉ tentative", e.EntiteLibelle);
            },
            e =>
            {
                Assert.Equal(TypeAudit.ConnexionRefusee, e.Type);
                Assert.Equal(compte.Id, e.UtilisateurId);
                Assert.Equal("Mot de passe incorrect · 1ʳᵉ tentative", e.EntiteLibelle);
            },
            e =>
            {
                Assert.Equal(TypeAudit.Connexion, e.Type);
                Assert.Equal("Connexion", e.Action);
                Assert.Equal(TypeEntite.Session, e.EntiteType);
                Assert.StartsWith("AUD-", e.Reference, StringComparison.Ordinal);
            });
        var json = JsonSerializer.Serialize(entrees);
        Assert.DoesNotContain("Secret-", json, StringComparison.Ordinal);
        Assert.DoesNotContain(ComptesDeTest.MotDePasse, json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Une_empreinte_ancienne_est_recalculee_a_la_connexion()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        var ancienne = new PasswordHasher<Utilisateur>().HashPassword(compte, ComptesDeTest.MotDePasse); // 100 000 itérations
        await api.AvecBaseAsync(db => db.Utilisateurs.Where(u => u.Id == compte.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.EmpreinteMotDePasse, ancienne)));

        using var client = api.Client();
        await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
        var nouvelle = await api.AvecBaseAsync(db => db.Utilisateurs.Where(u => u.Id == compte.Id).Select(u => u.EmpreinteMotDePasse).SingleAsync());
        Assert.NotEqual(ancienne, nouvelle);
        await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
    }

    private static string SansTraceId(JsonElement probleme) =>
        JsonSerializer.Serialize(probleme.EnumerateObject().Where(p => p.Name != "traceId").ToDictionary(p => p.Name, p => p.Value));
}

public sealed class FabriqueConnexion(BaseDeDonneesTests bd) : FabriqueApi(bd);
