using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Persistance;
using CliniRdv.Infrastructure.Securite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CliniRdv.Infrastructure.Demo;

/// <summary>Réglage <c>Demo:Activer</c> (variable <c>Demo__Activer=true</c>) : crée les comptes de démonstration au démarrage.</summary>
public sealed class OptionsDemo
{
    public const string Section = "Demo";
    public bool Activer { get; set; }
}

/// <summary>
/// Comptes de démonstration, identiques à ceux du front (<c>lib/demo.ts</c> <c>COMPTES</c>, README « Comptes de
/// démonstration »). Idempotent : un compte dont l'e-mail existe déjà n'est pas touché. Jamais en Production.
/// </summary>
public sealed partial class SeedDemo(CliniRdvDbContext db, HacheurMotDePasse hacheur, TimeProvider horloge, ILogger<SeedDemo> journal)
{
    public const string MotDePasseDemo = "Palmiers2026!";
    public const string EmailTemporaire = "m.kone@lespalmiers.ci";
    public const string MotDePasseTemporaireDemo = "Baobab-4827";

    private sealed record CompteDemo(string NomComplet, string Email, Role Role, string DerniereConnexion,
        bool Actif = true, string? DesactiveLe = null, bool Temporaire = false);

    private static readonly CompteDemo[] Comptes =
    [
        new("Kouadio Serge", "s.kouadio@lespalmiers.ci", Role.Admin, "2026-12-07T08:10:00Z"),
        new("Yapi Adjoua", "secretariat@lespalmiers.ci", Role.Secretaire, "2026-12-07T07:52:00Z"),
        new("Tanoh Fabienne", "f.tanoh@lespalmiers.ci", Role.Secretaire, "2026-12-05T08:15:00Z"),
        new("Brou Rachelle", "r.brou@lespalmiers.ci", Role.Secretaire, "2026-12-04T17:40:00Z"),
        new("Assi Prisca", "p.assi@lespalmiers.ci", Role.Secretaire, "2026-12-04T12:03:00Z", Actif: false, DesactiveLe: "2026-12-07T08:47:00Z"),
        new("Dr N’Guessan Paul", "n.paul@lespalmiers.ci", Role.Medecin, "2026-12-07T08:02:00Z"),
        new("Dr Koné Mariam", EmailTemporaire, Role.Medecin, "2026-12-04T09:12:00Z", Temporaire: true),
        new("Dr Bamba Fatou", "f.bamba@lespalmiers.ci", Role.Medecin, "2026-12-05T10:05:00Z"),
        new("Dr Yao Kouadio", "k.yao@lespalmiers.ci", Role.Medecin, "2026-12-07T07:58:00Z"),
        new("Dr Ehui Clarisse", "c.ehui@lespalmiers.ci", Role.Medecin, "2026-11-27T16:20:00Z", Actif: false, DesactiveLe: "2026-11-30T17:00:00Z"),
    ];

    /// <summary>Crée les comptes manquants ; renvoie leur nombre.</summary>
    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        var maintenant = horloge.GetUtcNow();
        var existants = await db.Utilisateurs.Select(u => u.Email).ToListAsync(ct);
        // Une empreinte par mot de passe distinct suffit (le sel est dans l'empreinte) : le seed reste rapide.
        var empreinteDemo = hacheur.Hacher(MotDePasseDemo);
        var crees = 0;
        foreach (var c in Comptes.Where(c => !existants.Contains(c.Email)))
        {
            db.Utilisateurs.Add(new Utilisateur
            {
                NomComplet = c.NomComplet,
                Email = Email.Normaliser(c.Email),
                Role = c.Role,
                Actif = c.Actif,
                DesactiveLe = c.DesactiveLe is null ? null : DateTimeOffset.Parse(c.DesactiveLe, System.Globalization.CultureInfo.InvariantCulture),
                DerniereConnexion = DateTimeOffset.Parse(c.DerniereConnexion, System.Globalization.CultureInfo.InvariantCulture),
                EmpreinteMotDePasse = c.Temporaire ? hacheur.Hacher(MotDePasseTemporaireDemo) : empreinteDemo,
                DoitChangerMotDePasse = c.Temporaire,
                TemporaireExpireLe = c.Temporaire ? maintenant + MotDePasseTemporaire.Validite : null,
                CreeLe = maintenant,
            });
            crees++;
        }
        await db.SaveChangesAsync(ct);
        ComptesDemoCrees(journal, crees, Comptes.Length);
        return crees;
    }

    // Journalisation générée à la compilation (source generator) : pas d'allocation si le niveau est désactivé.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Mode démo : {Crees} compte(s) de démonstration créé(s) ({Total} au total). Jamais en production.")]
    private static partial void ComptesDemoCrees(ILogger journal, int crees, int total);
}
