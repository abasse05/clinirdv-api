using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace CliniRdv.Infrastructure.Persistance;

/// <summary>
/// Utilisée seulement par l'outil <c>dotnet ef</c> (création de migrations) : il construit le DbContext sans lancer
/// l'API ni lire ses secrets. Créer une migration ne se connecte pas à la base ; la chaîne ci-dessous, sans mot de
/// passe, ne sert que si l'on appelle <c>dotnet ef database update</c> (préférer <c>dotnet run -- migrer</c>).
/// </summary>
internal sealed class FabriqueDesignTime : IDesignTimeDbContextFactory<CliniRdvDbContext>
{
    public CliniRdvDbContext CreateDbContext(string[] args)
    {
        var chaine = Environment.GetEnvironmentVariable("ConnectionStrings__CliniRdv")
            ?? "Host=localhost;Port=5432;Database=clinirdv;Username=devapi";
        var options = new DbContextOptionsBuilder<CliniRdvDbContext>();
        InjectionDependances.ConfigurerNpgsql(options, chaine);
        return new CliniRdvDbContext(options.Options);
    }
}
