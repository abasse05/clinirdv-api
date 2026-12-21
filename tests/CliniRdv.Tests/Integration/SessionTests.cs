using System.Net;
using CliniRdv.Domaine.Comptes;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Tests.Integration;

/// <summary>Rafraîchissement avec rotation, déconnexion, compte courant et révocation (regles-auth.md § 7, 8, 11).</summary>
public sealed class SessionTests(FabriqueSession api) : IClassFixture<FabriqueSession>
{
    private async Task<(Utilisateur Compte, ClientApi Client, SessionLue Session)> ConnecterAsync(Role role = Role.Secretaire)
    {
        var compte = await ComptesDeTest.CreerAsync(api, role);
        var client = api.Client();
        return (compte, client, await client.ConnecterAsync(compte.Email, ComptesDeTest.MotDePasse));
    }

    [Fact]
    public async Task Compte_courant_toujours_celui_du_jeton_sans_secret()
    {
        var (compte, client, session) = await ConnecterAsync(Role.Medecin);
        using (client)
        {
            using var reponse = await client.CompteAsync(session.Jetons.JetonAcces);
            var texte = await reponse.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
            Assert.Equal($"{{\"id\":\"{compte.Id}\",\"nomComplet\":\"Compte de test\",\"email\":\"{compte.Email}\",\"role\":\"Medecin\"}}", texte);
        }
    }

    [Fact]
    public async Task Sans_jeton_ou_avec_un_jeton_falsifie_401_session_expiree()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            using var sansJeton = await client.GetAsync("/auth/compte");
            var probleme = await ClientApi.LireProblemeAsync(sansJeton, HttpStatusCode.Unauthorized);
            Assert.Equal("Session expirée", probleme.GetProperty("title").GetString());
            Assert.Equal("Bearer", sansJeton.Headers.WwwAuthenticate.Single().Scheme);

            var falsifie = session.Jetons.JetonAcces[..^4] + "AAAA";
            using var reponse = await client.CompteAsync(falsifie);
            Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
        }
    }

    [Fact]
    public async Task Le_jeton_d_acces_expire_apres_quinze_minutes()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            api.Horloge.Advance(TimeSpan.FromMinutes(15) + AuthentificationTolerance);
            using var reponse = await client.CompteAsync(session.Jetons.JetonAcces);
            Assert.Equal(HttpStatusCode.Unauthorized, reponse.StatusCode);
        }
    }

    [Fact]
    public async Task Rotation_le_nouveau_jeton_fonctionne_l_ancien_est_refuse()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            using var r1 = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            var suivante = await ClientApi.LireAsync<SessionLue>(r1, HttpStatusCode.OK);
            Assert.NotEqual(session.Jetons.JetonRafraichissement, suivante.Jetons.JetonRafraichissement);
            Assert.NotEqual(session.Jetons.JetonAcces, suivante.Jetons.JetonAcces);

            using var ancien = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.Unauthorized, ancien.StatusCode);

            using var compte = await client.CompteAsync(suivante.Jetons.JetonAcces);
            Assert.Equal(HttpStatusCode.OK, compte.StatusCode);
        }
    }

    [Fact]
    public async Task Reutilisation_pendant_la_marge_refus_simple_sans_revoquer_la_session()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            using var r1 = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            var suivante = await ClientApi.LireAsync<SessionLue>(r1, HttpStatusCode.OK);
            api.Horloge.Advance(TimeSpan.FromSeconds(10));
            using var doublon = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.Unauthorized, doublon.StatusCode);
            using var r2 = await client.RafraichirAsync(suivante.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.OK, r2.StatusCode);
        }
    }

    [Fact]
    public async Task Reutilisation_apres_la_marge_revoque_toute_la_session()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            using var r1 = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            var suivante = await ClientApi.LireAsync<SessionLue>(r1, HttpStatusCode.OK);
            api.Horloge.Advance(TimeSpan.FromSeconds(31));
            using var vol = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.Unauthorized, vol.StatusCode);

            using var r2 = await client.RafraichirAsync(suivante.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.Unauthorized, r2.StatusCode);
            using var compte = await client.CompteAsync(suivante.Jetons.JetonAcces);
            Assert.Equal(HttpStatusCode.Unauthorized, compte.StatusCode);
        }
    }

    [Fact]
    public async Task Trente_minutes_d_inactivite_ferment_la_session()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            api.Horloge.Advance(TimeSpan.FromMinutes(30));
            using var reponse = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            var probleme = await ClientApi.LireProblemeAsync(reponse, HttpStatusCode.Unauthorized);
            Assert.Equal("Session expirée", probleme.GetProperty("title").GetString());
        }
    }

    [Fact]
    public async Task Une_session_active_meurt_quand_meme_huit_heures_apres_la_connexion()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            var jeton = session.Jetons.JetonRafraichissement;
            var fin = api.Horloge.GetUtcNow().AddHours(8);
            // Un rafraîchissement toutes les 20 minutes : jamais inactif, mais plafonné à 8 h.
            for (var i = 0; i < 23; i++)
            {
                api.Horloge.Advance(TimeSpan.FromMinutes(20));
                using var r = await client.RafraichirAsync(jeton);
                var s = await ClientApi.LireAsync<SessionLue>(r, HttpStatusCode.OK);
                Assert.True(s.Jetons.JetonRafraichissementExpireLe.ToUnixTimeSeconds() <= fin.ToUnixTimeSeconds());
                jeton = s.Jetons.JetonRafraichissement;
            }
            api.Horloge.Advance(TimeSpan.FromMinutes(20)); // 8 h pile
            using var refuse = await client.RafraichirAsync(jeton);
            Assert.Equal(HttpStatusCode.Unauthorized, refuse.StatusCode);
        }
    }

    [Fact]
    public async Task Deconnexion_revoque_la_session_jeton_d_acces_compris()
    {
        var (_, client, session) = await ConnecterAsync();
        using (client)
        {
            using var deconnexion = await client.PostAsync("/auth/deconnexion", new { jetonRafraichissement = session.Jetons.JetonRafraichissement });
            Assert.Equal(HttpStatusCode.NoContent, deconnexion.StatusCode);
            using var rafraichir = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.Unauthorized, rafraichir.StatusCode);
            using var compte = await client.CompteAsync(session.Jetons.JetonAcces);
            Assert.Equal(HttpStatusCode.Unauthorized, compte.StatusCode);
        }
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"jetonRafraichissement\":\"inconnu\"}")]
    [InlineData("{\"jetonRafraichissement\":\"QGcG2MYWjvQbpys7yb5Y419jvm3ar2NDy65H8fOhK0Y\"}")]
    public async Task Deconnexion_toujours_204_meme_jeton_absent_ou_inconnu(string corps)
    {
        using var client = api.Client();
        using var reponse = await client.PostBrutAsync("/auth/deconnexion", corps);
        Assert.Equal(HttpStatusCode.NoContent, reponse.StatusCode);
    }

    [Fact]
    public async Task Rafraichissement_sans_jeton_400_jeton_inconnu_401()
    {
        using var client = api.Client();
        using var sans = await client.PostBrutAsync("/auth/rafraichissement", "{}");
        Assert.Equal(HttpStatusCode.BadRequest, sans.StatusCode);
        using var inconnu = await client.RafraichirAsync("QGcG2MYWjvQbpys7yb5Y419jvm3ar2NDy65H8fOhK0Y");
        Assert.Equal(HttpStatusCode.Unauthorized, inconnu.StatusCode);
    }

    [Fact]
    public async Task Generation_avancee_par_l_admin_revocation_immediate_de_toutes_les_sessions()
    {
        var (compte, client, session) = await ConnecterAsync();
        using (client)
        {
            // Ce que feront désactivation, réinitialisation et changement de rôle (lot Comptes).
            await api.AvecBaseAsync(db => db.Utilisateurs.Where(u => u.Id == compte.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.GenerationSession, u => u.GenerationSession + 1)));
            using var compteLu = await client.CompteAsync(session.Jetons.JetonAcces);
            Assert.Equal(HttpStatusCode.Unauthorized, compteLu.StatusCode);
            using var rafraichir = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.Unauthorized, rafraichir.StatusCode);
        }
    }

    [Fact]
    public async Task Compte_desactive_401_immediat()
    {
        var (compte, client, session) = await ConnecterAsync();
        using (client)
        {
            await api.AvecBaseAsync(db => db.Utilisateurs.Where(u => u.Id == compte.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.Actif, false)));
            using var compteLu = await client.CompteAsync(session.Jetons.JetonAcces);
            Assert.Equal(HttpStatusCode.Unauthorized, compteLu.StatusCode);
            using var rafraichir = await client.RafraichirAsync(session.Jetons.JetonRafraichissement);
            Assert.Equal(HttpStatusCode.Unauthorized, rafraichir.StatusCode);
        }
    }

    /// <summary>Tolérance d'horloge de la validation JWT (30 s), plus une seconde.</summary>
    private static readonly TimeSpan AuthentificationTolerance = TimeSpan.FromSeconds(31);
}

public sealed class FabriqueSession(BaseDeDonneesTests bd) : FabriqueApi(bd);
