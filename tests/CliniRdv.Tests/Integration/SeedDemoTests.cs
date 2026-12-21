using CliniRdv.Domaine.Comptes;
using CliniRdv.Infrastructure.Demo;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CliniRdv.Tests.Integration;

/// <summary>Données de démonstration : mêmes comptes que le front, idempotent.</summary>
public sealed class SeedDemoTests(FabriqueSeed api) : IClassFixture<FabriqueSeed>
{
    private async Task<int> SemerAsync()
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<SeedDemo>().ExecuterAsync();
    }

    [Fact]
    public async Task Cree_les_dix_comptes_du_front_une_seule_fois()
    {
        Assert.Equal(10, await SemerAsync());
        Assert.Equal(0, await SemerAsync());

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
    }
}

public sealed class FabriqueSeed(BaseDeDonneesTests bd) : FabriqueApi(bd);
