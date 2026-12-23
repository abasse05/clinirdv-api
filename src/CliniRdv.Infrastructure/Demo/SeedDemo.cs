using System.Globalization;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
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

/// <summary>Ce que le seed a créé (0 et 0 : tout existait déjà).</summary>
public sealed record ResultatSeed(int Comptes, int Medecins);

/// <summary>
/// Comptes et fiches médecins de démonstration, identiques à ceux du front (<c>lib/demo.ts</c> <c>COMPTES</c> et
/// <c>MEDECINS</c>, README « Comptes de démonstration »). Idempotent : un compte dont l'e-mail existe déjà, une fiche
/// dont l'identifiant (fixe) existe déjà ne sont pas touchés ; un compte Médecin sans fiche est rattaché à la sienne.
/// Jamais en Production.
/// </summary>
public sealed partial class SeedDemo(CliniRdvDbContext db, HacheurMotDePasse hacheur, TimeProvider horloge, ILogger<SeedDemo> journal)
{
    public const string MotDePasseDemo = "Palmiers2026!";
    public const string EmailTemporaire = "m.kone@lespalmiers.ci";
    public const string MotDePasseTemporaireDemo = "Baobab-4827";

    private sealed record CompteDemo(string NomComplet, string Email, Role Role, string DerniereConnexion,
        bool Actif = true, string? DesactiveLe = null, bool Temporaire = false);

    private sealed record MedecinDemo(Guid Id, string Nom, string Prenoms, string Specialite, PlageHoraire[] Horaires,
        string? EmailCompte, bool Actif = true, string? Motif = null, string? DateRetour = null);

    /// <summary>Plages identiques pour plusieurs jours (<c>plages</c> de lib/demo.ts).</summary>
    private static PlageHoraire[] Plages(int[] jours, params (string Debut, string Fin)[] creneaux) =>
        [.. jours.SelectMany(j => creneaux.Select(c => new PlageHoraire(j, ReglesHoraires.LireHeure(c.Debut), ReglesHoraires.LireHeure(c.Fin))))];

    /// <summary>Identifiants fixes : le seed reconnaît ses fiches même renommées par l'Admin.</summary>
    public static readonly Guid IdNGuessan = new("0193f7a0-0000-7000-8000-000000000001");
    public static readonly Guid IdKone = new("0193f7a0-0000-7000-8000-000000000002");
    public static readonly Guid IdBamba = new("0193f7a0-0000-7000-8000-000000000003");
    public static readonly Guid IdYao = new("0193f7a0-0000-7000-8000-000000000004");
    public static readonly Guid IdKambire = new("0193f7a0-0000-7000-8000-000000000005");
    public static readonly Guid IdEhui = new("0193f7a0-0000-7000-8000-000000000006");

    private static readonly MedecinDemo[] Medecins =
    [
        // Le lundi après-midi s'arrête à 16h00 (maquette M-Bureau : « 2 créneaux libres »).
        new(IdNGuessan, "N’Guessan", "Paul", "Médecine générale",
            [.. Plages([1], ("08:00", "12:00"), ("14:00", "16:00")), .. Plages([2, 3, 4, 5], ("08:00", "12:00"), ("14:00", "17:00"))],
            "n.paul@lespalmiers.ci"),
        new(IdKone, "Koné", "Mariam", "Pédiatrie", Plages([1, 2, 3, 4, 5, 6], ("08:00", "12:00")), EmailTemporaire),
        new(IdBamba, "Bamba", "Fatou", "Gynécologie", Plages([1, 3, 5], ("08:00", "12:00"), ("14:00", "17:00")), "f.bamba@lespalmiers.ci"),
        new(IdYao, "Yao", "Kouadio", "Cardiologie", Plages([1, 4], ("08:00", "17:00")), "k.yao@lespalmiers.ci"),
        // Sans compte : pour tester « Créer son compte » depuis la fiche (maquette G-Mobile 04).
        new(IdKambire, "Kambiré", "Désiré", "Ophtalmologie", Plages([2, 4, 6], ("08:00", "12:00")), null),
        new(IdEhui, "Ehui", "Clarisse", "Médecine générale", [], "c.ehui@lespalmiers.ci", Actif: false, Motif: "En congé", DateRetour: "2026-12-14"),
    ];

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

    /// <summary>Crée les comptes et les fiches manquants, puis rattache les comptes Médecin à leur fiche.</summary>
    public async Task<ResultatSeed> ExecuterAsync(CancellationToken ct = default)
    {
        var comptes = await SemerComptesAsync(ct);
        var medecins = await SemerMedecinsAsync(ct);
        ComptesDemoCrees(journal, comptes, Comptes.Length, medecins, Medecins.Length);
        return new ResultatSeed(comptes, medecins);
    }

    private async Task<int> SemerComptesAsync(CancellationToken ct)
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
                DesactiveLe = c.DesactiveLe is null ? null : DateTimeOffset.Parse(c.DesactiveLe, CultureInfo.InvariantCulture),
                DerniereConnexion = DateTimeOffset.Parse(c.DerniereConnexion, CultureInfo.InvariantCulture),
                EmpreinteMotDePasse = c.Temporaire ? hacheur.Hacher(MotDePasseTemporaireDemo) : empreinteDemo,
                DoitChangerMotDePasse = c.Temporaire,
                TemporaireExpireLe = c.Temporaire ? maintenant + MotDePasseTemporaire.Validite : null,
                CreeLe = maintenant,
            });
            crees++;
        }
        await db.SaveChangesAsync(ct);
        return crees;
    }

    private async Task<int> SemerMedecinsAsync(CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        var ids = Medecins.Select(m => m.Id).ToList();
        var existants = await db.Medecins.Where(m => ids.Contains(m.Id)).Select(m => m.Id).ToListAsync(ct);
        var crees = 0;
        foreach (var m in Medecins.Where(m => !existants.Contains(m.Id)))
        {
            db.Medecins.Add(new Medecin
            {
                Id = m.Id,
                Nom = m.Nom,
                Prenoms = m.Prenoms,
                Specialite = m.Specialite,
                DureeCreneau = 30,
                Horaires = [.. m.Horaires],
                Actif = m.Actif,
                MotifInactivite = m.Motif,
                DateRetour = m.DateRetour is null ? null : DateOnly.Parse(m.DateRetour, CultureInfo.InvariantCulture),
                CreeLe = maintenant,
            });
            crees++;
        }
        await db.SaveChangesAsync(ct);

        // Rattachement : seulement un compte encore sans fiche, à une fiche encore sans compte.
        foreach (var m in Medecins.Where(m => m.EmailCompte is not null))
        {
            var compte = await db.Utilisateurs.SingleOrDefaultAsync(u => u.Email == m.EmailCompte, ct);
            if (compte is null || compte.MedecinId is not null || await db.Utilisateurs.AnyAsync(u => u.MedecinId == m.Id, ct)) continue;
            compte.MedecinId = m.Id;
            await db.SaveChangesAsync(ct);
        }
        return crees;
    }

    // Journalisation générée à la compilation (source generator) : pas d'allocation si le niveau est désactivé.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Mode démo : {Crees} compte(s) créé(s) sur {Total}, {MedecinsCrees} fiche(s) médecin créée(s) sur {MedecinsTotal}. Jamais en production.")]
    private static partial void ComptesDemoCrees(ILogger journal, int crees, int total, int medecinsCrees, int medecinsTotal);
}
