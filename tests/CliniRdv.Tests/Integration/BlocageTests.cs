using System.Net;
using CliniRdv.Domaine.Audit;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Tests.Integration;

/// <summary>Blocage par couple (IP, e-mail) après 5 échecs en 15 minutes (regles-auth.md § 3).</summary>
public sealed class BlocageTests(FabriqueBlocage api) : IClassFixture<FabriqueBlocage>
{
    private static async Task EchouerAsync(ClientApi client, string email, int fois)
    {
        for (var i = 0; i < fois; i++)
        {
            using var reponse = await client.ConnexionAsync(email, "Mauvais-mot-de-passe1");
            Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
        }
    }

    [Fact]
    public async Task Cinq_echecs_bloquent_le_couple_ip_email_quinze_minutes()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var client = api.Client();
        await EchouerAsync(client, compte.Email, 5);

        // Même le bon mot de passe est refusé pendant le blocage.
        using var bloque = await client.ConnexionAsync(compte.Email, ComptesDeTest.MotDePasse);
        var probleme = await ClientApi.LireProblemeAsync(bloque, (HttpStatusCode)429);
        Assert.Equal("Trop de tentatives", probleme.GetProperty("title").GetString());
        Assert.Equal(TimeSpan.FromMinutes(15), bloque.Headers.RetryAfter?.Delta);

        api.Horloge.Advance(TimeSpan.FromMinutes(14));
        using var encore = await client.ConnexionAsync(compte.Email, ComptesDeTest.MotDePasse);
        Assert.Equal(TimeSpan.FromMinutes(1), encore.Headers.RetryAfter?.Delta);

        api.Horloge.Advance(TimeSpan.FromMinutes(1));
        await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
    }

    [Fact]
    public async Task Le_collegue_reste_libre_depuis_son_propre_poste()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var attaquant = api.Client();
        await EchouerAsync(attaquant, compte.Email, 5);
        using var collegue = api.Client();
        await collegue.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
    }

    [Fact]
    public async Task Une_adresse_inconnue_est_bloquee_de_la_meme_facon()
    {
        var inconnu = $"inconnu-{Guid.NewGuid():N}@tests.ci";
        using var client = api.Client();
        await EchouerAsync(client, inconnu, 5);
        using var reponse = await client.ConnexionAsync(inconnu, "Mauvais-mot-de-passe1");
        Assert.Equal((HttpStatusCode)429, reponse.StatusCode);
    }

    [Fact]
    public async Task Une_connexion_reussie_remet_le_compteur_a_zero()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        using var client = api.Client();
        await EchouerAsync(client, compte.Email, 4);
        await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
        await EchouerAsync(client, compte.Email, 4);
        await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse);
    }

    [Fact]
    public async Task Le_blocage_est_journalise()
    {
        var compte = await ComptesDeTest.CreerAsync(api);
        var ip = FabriqueApi.NouvelleIp();
        using var client = api.Client(ip);
        await EchouerAsync(client, compte.Email, 5);
        var actions = await api.AvecBaseAsync(db => db.JournalAudit.AsNoTracking()
            .Where(e => e.AdresseIp == ip && e.Type == TypeAudit.ConnexionRefusee).OrderBy(e => e.Numero)
            .Select(e => new { e.Action, e.EntiteLibelle }).ToListAsync());
        Assert.Equal(6, actions.Count);
        Assert.Equal("Mot de passe incorrect · 5ᵉ tentative", actions[4].EntiteLibelle);
        Assert.Equal("Connexion bloquée", actions[5].Action);
    }
}

/// <summary>Limite par IP, tous e-mails confondus (RateLimiter), avec une limite basse.</summary>
public sealed class LimiteParIpTests(FabriqueLimiteBasse api) : IClassFixture<FabriqueLimiteBasse>
{
    [Fact]
    public async Task Au_dela_de_la_limite_par_ip_429_avec_retry_after_quel_que_soit_l_email()
    {
        using var client = api.Client();
        for (var i = 0; i < 3; i++)
        {
            using var reponse = await client.ConnexionAsync($"e{i}-{Guid.NewGuid():N}@tests.ci", "Mauvais-mot-de-passe1");
            Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
        }
        using var refuse = await client.ConnexionAsync($"autre-{Guid.NewGuid():N}@tests.ci", "Mauvais-mot-de-passe1");
        var probleme = await ClientApi.LireProblemeAsync(refuse, (HttpStatusCode)429);
        Assert.Equal("Trop de tentatives", probleme.GetProperty("title").GetString());
        Assert.NotNull(refuse.Headers.RetryAfter?.Delta);

        // Une autre adresse IP n'est pas concernée.
        using var autreIp = api.Client();
        using var libre = await autreIp.ConnexionAsync($"x-{Guid.NewGuid():N}@tests.ci", "Mauvais-mot-de-passe1");
        Assert.Equal(HttpStatusCode.Unauthorized, libre.StatusCode);
    }
}

public sealed class FabriqueBlocage(BaseDeDonneesTests bd) : FabriqueApi(bd);

public sealed class FabriqueLimiteBasse(BaseDeDonneesTests bd) : FabriqueApi(bd)
{
    protected override int LimiteIp => 3;
}
