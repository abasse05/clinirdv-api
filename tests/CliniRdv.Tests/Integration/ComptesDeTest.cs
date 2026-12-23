using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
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
        FabriqueApi fabrique, Role role = Role.Secretaire, bool actif = true, bool temporaire = false, TimeSpan? validiteTemporaire = null,
        Guid? medecinId = null)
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
            MedecinId = medecinId,
        };
        await fabrique.AvecBaseAsync(async db =>
        {
            db.Utilisateurs.Add(utilisateur);
            await db.SaveChangesAsync();
        });
        return utilisateur;
    }

    /// <summary>Crée le compte et ouvre une session : (compte, client à l'IP propre au test, jeton d'accès).</summary>
    public static async Task<(Utilisateur Compte, ClientApi Client, string Jeton)> ConnecterAsync(
        FabriqueApi fabrique, Role role, Guid? medecinId = null, bool temporaire = false)
    {
        var compte = await CreerAsync(fabrique, role, temporaire: temporaire, medecinId: medecinId);
        var client = fabrique.Client();
        // La connexion n'écrit que dans connexions_comptes : la version lue à la création reste valable.
        var session = await client.ConnecterAsync(compte.Email, temporaire ? Temporaire : MotDePasse);
        return (compte, client, session.Jetons.JetonAcces);
    }
}

/// <summary>Fiches médecins propres à chaque test : nom de lettres aléatoires (les noms n'admettent pas de chiffres).</summary>
public static class MedecinsDeTest
{
    /// <summary>« Testqhzkw… » : unique, et valide pour la règle des noms.</summary>
    public static string NomUnique() =>
        "Test" + new string([.. Enumerable.Range(0, 10).Select(_ => (char)('a' + System.Security.Cryptography.RandomNumberGenerator.GetInt32(26)))]);

    public static async Task<Medecin> CreerAsync(FabriqueApi fabrique, bool actif = true, string? nom = null)
    {
        var medecin = new Medecin
        {
            Nom = nom ?? NomUnique(),
            Prenoms = "Awa",
            Specialite = "Pédiatrie",
            DureeCreneau = 30,
            Horaires = [new PlageHoraire(1, new TimeOnly(8, 0), new TimeOnly(12, 0))],
            Actif = actif,
            MotifInactivite = actif ? null : "En congé",
            CreeLe = fabrique.Horloge.GetUtcNow(),
        };
        await fabrique.AvecBaseAsync(async db =>
        {
            db.Medecins.Add(medecin);
            await db.SaveChangesAsync();
        });
        return medecin;
    }

    /// <summary>Corps valide de création ou de modification (fiche complète).</summary>
    public static Dictionary<string, object?> Corps(string? nom = null) => new()
    {
        ["nom"] = nom ?? NomUnique(),
        ["prenoms"] = "Awa",
        ["specialite"] = "Pédiatrie",
        ["dureeCreneau"] = 30,
        ["actif"] = true,
        ["horaires"] = new[] { new { jour = 1, debut = "08:00", fin = "12:00" } },
        ["motifInactivite"] = null,
        ["dateRetour"] = null,
    };
}
