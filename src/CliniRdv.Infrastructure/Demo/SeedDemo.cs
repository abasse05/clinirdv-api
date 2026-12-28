using System.Globalization;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Patients;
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

/// <summary>Ce que le seed a créé (que des 0 : tout existait déjà).</summary>
public sealed record ResultatSeed(int Comptes, int Medecins, int Patients);

/// <summary>
/// Comptes, fiches médecins et dossiers patients de démonstration, identiques à ceux du front (<c>lib/demo.ts</c>
/// <c>COMPTES</c>, <c>MEDECINS</c> et <c>PATIENTS</c>, README « Comptes de démonstration »). Idempotent : un compte dont
/// l'e-mail existe déjà, une fiche ou un dossier dont l'identifiant (fixe) existe déjà ne sont pas touchés ; un compte
/// Médecin sans fiche est rattaché à la sienne.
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

    private sealed record PatientDemo(int Numero, string Nom, string Prenoms, Sexe Sexe, string Naissance, string Telephone,
        string CreeLe, string? Adresse = null);

    /// <summary>Auteur des dossiers de démonstration (<c>creePar</c> de lib/demo.ts).</summary>
    public const string AuteurPatientsDemo = "Yapi Adjoua";

    /// <summary>
    /// Identifiant fixe d'un dossier de démonstration, lisible : p-412 → <c>0193f7a0-0001-7000-8000-000000000412</c>.
    /// </summary>
    public static Guid IdPatient(int numero) => new($"0193f7a0-0001-7000-8000-{numero.ToString("D12", CultureInfo.InvariantCulture)}");

    /// <summary>Les 35 patients de <c>LIGNES_PATIENTS</c> (lib/demo.ts), dans le même ordre.</summary>
    private static readonly PatientDemo[] Patients =
    [
        new(412, "Kouassi", "Aya", Sexe.Femme, "1981-03-14", "+2250708123456", "2023-02-10T10:12:00Z", "Cocody Angré, 8ᵉ tranche, Abidjan"),
        new(87, "Traoré", "Ibrahim", Sexe.Homme, "2021-05-02", "+2250747901123", "2021-06-14T09:30:00Z", "Cocody Riviera 3, Abidjan"),
        new(233, "Diabaté", "Awa", Sexe.Femme, "1997-08-21", "+2250758332109", "2024-04-02T11:05:00Z"),
        new(301, "Ouattara", "Seydou", Sexe.Homme, "1968-02-11", "+2250707648815", "2022-09-19T08:40:00Z", "Bingerville, Abidjan"),
        new(519, "Konan", "Affoué", Sexe.Femme, "1989-06-30", "+2250749127044", "2025-01-08T15:22:00Z"),
        new(144, "Coulibaly", "Adama", Sexe.Homme, "2020-01-09", "+2250788054162", "2020-02-03T10:00:00Z"),
        new(608, "Gnagne", "Christelle", Sexe.Femme, "1995-04-17", "+2250759261307", "2026-06-11T09:48:00Z"),
        new(377, "Kacou", "Jean-Marc", Sexe.Homme, "1960-10-03", "+2250777415230", "2021-11-23T14:15:00Z", "Cocody Saint-Jean, Abidjan"),
        new(205, "Koffi", "Ange", Sexe.Homme, "1992-05-19", "+2250741296308", "2024-08-12T09:05:00Z", "Cocody Danga, Abidjan"),
        new(118, "Bamba", "Koffi", Sexe.Homme, "1975-09-02", "+2250505318742", "2022-03-29T16:10:00Z"),
        new(266, "Yao", "Adjoua", Sexe.Femme, "1986-12-23", "+2250102457719", "2023-07-04T08:25:00Z"),
        new(342, "Dosso", "Karim", Sexe.Homme, "1979-07-08", "+2250701839264", "2022-12-12T10:45:00Z"),
        new(455, "Ehui", "Marcelle", Sexe.Femme, "1971-01-27", "+2250545902318", "2024-10-21T13:30:00Z"),
        new(489, "Sylla", "Mariétou", Sexe.Femme, "1983-11-05", "+2250778216493", "2025-05-16T09:00:00Z"),
        new(398, "Brou", "Estelle", Sexe.Femme, "1964-08-14", "+2252722445170", "2021-03-08T11:20:00Z", "Cocody II Plateaux, Abidjan"),
        new(704, "Aka", "Bénédicte", Sexe.Femme, "1958-02-19", "+2250767104582", "2025-09-30T10:35:00Z"),
        new(621, "Diallo", "Moussa", Sexe.Homme, "1955-06-25", "+2250171624058", "2023-12-05T08:50:00Z"),
        new(633, "Kambou", "Rokia", Sexe.Femme, "2019-09-14", "+2250749552871", "2019-10-01T09:10:00Z"),
        new(640, "N’Dri", "Yann", Sexe.Homme, "2022-02-03", "+2250708991244", "2022-03-15T10:30:00Z"),
        new(646, "Assi", "Grâce", Sexe.Femme, "2017-07-21", "+2250556120938", "2018-01-09T14:00:00Z"),
        new(657, "Soro", "Fatim", Sexe.Femme, "2015-12-01", "+2250104772369", "2016-02-22T11:40:00Z"),
        new(662, "Kouadio", "Emmanuel", Sexe.Homme, "2018-03-26", "+2250767551832", "2018-05-07T09:15:00Z"),
        new(673, "Adou", "Michel", Sexe.Homme, "1972-04-15", "+2250727839105", "2024-01-17T15:05:00Z"),
        new(684, "Kra", "Lucien", Sexe.Homme, "1948-11-30", "+2250708456213", "2020-08-26T10:20:00Z"),
        new(695, "Coulibaly", "Aminata", Sexe.Femme, "1978-05-05", "+2250759817426", "2025-11-03T08:55:00Z"),
        new(697, "Konaté", "Ali", Sexe.Homme, "1985-10-17", "+2250712983470", "2023-05-25T12:10:00Z"),
        // Créés pendant la semaine 49.
        new(668, "Tanoh", "Prisca", Sexe.Femme, "1987-09-09", "+2250574126630", "2026-12-01T08:35:00Z"),
        new(679, "Yéo", "Mariam", Sexe.Femme, "2001-06-18", "+2250140593827", "2026-12-02T10:05:00Z"),
        new(651, "Beugré", "Junior", Sexe.Homme, "2023-04-11", "+2250789340216", "2026-12-03T09:20:00Z"),
        new(690, "Amani", "Ruth", Sexe.Femme, "1994-01-22", "+2250597245108", "2026-12-04T14:45:00Z"),
        // Créés le lundi 7 décembre, avant 09h20 (semaine 50).
        new(702, "Zadi", "Hervé", Sexe.Homme, "1999-03-30", "+2250150734286", "2026-12-07T07:52:00Z"),
        new(703, "Touré", "Salimata", Sexe.Femme, "1993-10-11", "+2250586231947", "2026-12-07T08:20:00Z"),
        new(701, "Kouamé", "Nadège", Sexe.Femme, "1990-04-02", "+2250709883152", "2026-12-07T09:11:00Z"),
        // Noms longs, hors maquettes : affichage d'un nom long partout.
        new(711, "N’Guessan", "Kouassi Affoué Marie-Laure", Sexe.Femme, "1986-09-25", "+2250709456123", "2025-03-11T10:40:00Z", "Cocody Riviera Palmeraie, Abidjan"),
        new(712, "Bamba", "Koffi Kouadio Jean-Marie Célestin", Sexe.Homme, "1971-02-08", "+2250564718293", "2024-06-19T15:25:00Z"),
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
        var patients = await SemerPatientsAsync(ct);
        ComptesDemoCrees(journal, comptes, Comptes.Length, medecins, Medecins.Length, patients, Patients.Length);
        return new ResultatSeed(comptes, medecins, patients);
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

    /// <summary>
    /// Dossiers manquants, avec leur numéro du front (P-00412…). Puis la séquence des numéros est placée sur le plus
    /// grand numéro existant : sans cela, les créations suivantes tireraient 1, 2, 3… jusqu'à heurter P-00087.
    /// </summary>
    private async Task<int> SemerPatientsAsync(CancellationToken ct)
    {
        var ids = Patients.Select(p => IdPatient(p.Numero)).ToList();
        var existants = await db.Patients.Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct);
        var crees = 0;
        foreach (var p in Patients.Where(p => !existants.Contains(IdPatient(p.Numero))))
        {
            var patient = Patient.Creer(
                new DonneesPatient(p.Nom, p.Prenoms, p.Sexe, DateOnly.Parse(p.Naissance, CultureInfo.InvariantCulture), p.Telephone, p.Adresse),
                AuteurPatientsDemo, DateTimeOffset.Parse(p.CreeLe, CultureInfo.InvariantCulture));
            patient.Id = IdPatient(p.Numero);
            patient.Numero = p.Numero;
            db.Patients.Add(patient);
            crees++;
        }
        await db.SaveChangesAsync(ct);
        // setval(séquence, max) : la prochaine valeur sera max + 1 (P-00713 sur une base neuve).
        await db.Database.ExecuteSqlAsync(
            $"SELECT setval(pg_get_serial_sequence('patients', 'numero'), (SELECT max(numero) FROM patients))", ct);
        return crees;
    }

    // Journalisation générée à la compilation (source generator) : pas d'allocation si le niveau est désactivé.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Mode démo : {Crees} compte(s) créé(s) sur {Total}, {MedecinsCrees} fiche(s) médecin créée(s) sur {MedecinsTotal}, {PatientsCrees} dossier(s) patient créé(s) sur {PatientsTotal}. Jamais en production.")]
    private static partial void ComptesDemoCrees(ILogger journal, int crees, int total, int medecinsCrees, int medecinsTotal, int patientsCrees, int patientsTotal);
}
