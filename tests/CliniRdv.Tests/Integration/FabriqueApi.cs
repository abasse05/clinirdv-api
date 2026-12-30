using System.Security.Cryptography;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace CliniRdv.Tests.Integration;

/// <summary>
/// L'API complète en mémoire (WebApplicationFactory : le vrai Program.cs, sans réseau), branchée sur la base de test,
/// avec une horloge pilotable (FakeTimeProvider) et des secrets propres aux tests. Une fabrique par classe de test.
/// </summary>
public class FabriqueApi(BaseDeDonneesTests bd) : WebApplicationFactory<Program>
{
    public const string CleBff = "cle-bff-des-tests-0123456789abcdef0123456789";

    /// <summary>Part de <see cref="Depart"/> ; avancer avec <c>Horloge.Advance(...)</c> (jamais en arrière).</summary>
    public FakeTimeProvider Horloge => _horloge ??= new FakeTimeProvider(Depart);
    private FakeTimeProvider? _horloge;

    /// <summary>Premier « maintenant » de l'API : l'heure réelle, sauf pour une fabrique calée sur une date connue.</summary>
    protected virtual DateTimeOffset Depart => DateTimeOffset.UtcNow;

    /// <summary>Limite de la connexion par IP : haute par défaut, pour ne pas gêner les autres tests.</summary>
    protected virtual int LimiteIp => 10_000;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Environnement « Testing » : ni user-secrets de développement, ni seed de démo.
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CliniRdv", bd.ChaineConnexion);
        builder.UseSetting("Jwt:CleSignature", Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        builder.UseSetting("Bff:Cle", CleBff);
        builder.UseSetting("LimiteIp:Requetes", LimiteIp.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Maintenance:Activer", "false");
        builder.UseSetting("Logging:LogLevel:Default", "Warning");
        builder.UseSetting("Logging:LogLevel:CliniRdv.Infrastructure.Demo", "Error");
        // ConfigureTestServices s'exécute après Program.cs : on y remplace l'horloge système.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Horloge);
        });
    }

    /// <summary>Client HTTP qui se présente comme le BFF, depuis une adresse IP propre au test.</summary>
    public ClientApi Client(string? ip = null)
    {
        var http = CreateClient();
        http.DefaultRequestHeaders.Add("X-Cle-Bff", CleBff);
        http.DefaultRequestHeaders.Add("X-Ip-Client", ip ?? NouvelleIp());
        return new ClientApi(http);
    }

    /// <summary>Exécute du code avec un DbContext neuf (préparer ou vérifier des données en base).</summary>
    public async Task<T> AvecBaseAsync<T>(Func<CliniRdvDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<CliniRdvDbContext>());
    }

    public Task AvecBaseAsync(Func<CliniRdvDbContext, Task> action) =>
        AvecBaseAsync(async db => { await action(db); return true; });

    /// <summary>Adresse IP unique (plage de documentation 198.18.0.0/15) : compteurs de blocage isolés entre tests.</summary>
    public static string NouvelleIp()
    {
        var n = RandomNumberGenerator.GetInt32(1, 1 << 17);
        return $"198.{18 + (n >> 16)}.{(n >> 8) & 0xFF}.{n & 0xFF}";
    }
}
