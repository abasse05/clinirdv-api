using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Securite;
using Microsoft.Extensions.DependencyInjection;

namespace CliniRdv.Tests.Integration;

/// <summary>Crée directement en base des comptes propres à chaque test (e-mail unique, mot de passe connu).</summary>
public static class ComptesDeTest
{
    public const string MotDePasse = "Lagune-Ebrie2026";
    public const string Temporaire = "Iroko-5512";

    public static async Task<Utilisateur> CreerAsync(
        FabriqueApi fabrique, Role role = Role.Secretaire, bool actif = true, bool temporaire = false, TimeSpan? validiteTemporaire = null)
    {
        var hacheur = fabrique.Services.GetRequiredService<HacheurMotDePasse>();
        var maintenant = fabrique.Horloge.GetUtcNow();
        var utilisateur = new Utilisateur
        {
            NomComplet = "Compte de test",
            Email = $"t-{Guid.NewGuid():N}@tests.ci",
            Role = role,
            Actif = actif,
            DesactiveLe = actif ? null : maintenant,
            EmpreinteMotDePasse = hacheur.Hacher(temporaire ? Temporaire : MotDePasse),
            DoitChangerMotDePasse = temporaire,
            TemporaireExpireLe = temporaire ? maintenant + (validiteTemporaire ?? MotDePasseTemporaire.Validite) : null,
            CreeLe = maintenant,
        };
        await fabrique.AvecBaseAsync(async db =>
        {
            db.Utilisateurs.Add(utilisateur);
            await db.SaveChangesAsync();
        });
        return utilisateur;
    }
}
