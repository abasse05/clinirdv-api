using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CliniRdv.Infrastructure.Demo;

/// <summary>Un RDV du magasin de démo du front, tel qu'exporté (dates de la semaine du 7 décembre 2026).</summary>
public sealed record LigneRdvDemo(string Id, string Patient, string Medecin, DateTimeOffset Debut, DateTimeOffset Fin, string Motif,
    string? Precisions, StatutRdv Statut, MotifAnnulation? MotifAnnulation, string? CommentaireAnnulation, bool RappelSms, string CreePar,
    DateTimeOffset CreeLe);

public abstract record ResultatReinitialisationDemo
{
    private ResultatReinitialisationDemo() { }

    /// <summary><c>Demo__Activer</c> n'est pas activé : rien n'est lu ni écrit.</summary>
    public sealed record DemoInactive : ResultatReinitialisationDemo;

    /// <summary>Médecins ou patients de démonstration absents : l'API doit avoir démarré une fois avec la démo activée.</summary>
    public sealed record DonneesAbsentes : ResultatReinitialisationDemo;

    /// <summary>Les RDV de démo sont déjà calés sur la semaine courante : rien n'est écrit.</summary>
    public sealed record DejaCalee(int Presents) : ResultatReinitialisationDemo;

    /// <summary>RDV de démo recréés, calés sur la semaine du <paramref name="Lundi"/> ; <paramref name="Sautes"/> : créneau tenu par un RDV d'utilisateur.</summary>
    public sealed record Reinitialisee(int Crees, int Sautes, DateOnly Lundi) : ResultatReinitialisationDemo;
}

/// <summary>
/// Réinitialisation des RDV de démonstration, pour une démo « vivante » : les 381 RDV du magasin de démo du front
/// (<c>RDV_DEMO</c> de lib/demo.ts, exportés dans <c>Demo/rendez-vous-demo.json</c>), décalés sur la semaine courante et
/// remis en accord avec l'heure réelle (<see cref="ReglesDemo"/>).
/// <list type="bullet">
/// <item>Critère unique : <c>Demo__Activer=true</c>, quel que soit l'environnement. Le garde-fou « pas de démo en
///   Production » reste au démarrage (<c>Commandes.PreparerAsync</c>) ; une démo hébergée tourne en environnement
///   <c>Demo</c>.</item>
/// <item>Ne touche qu'aux RDV de démo, reconnus à leur identifiant fixe (<see cref="IdRdv"/>) : jamais aux RDV pris par un
///   utilisateur. Un RDV de démo dont le créneau est tenu par un RDV d'utilisateur (même médecin ou même patient) est
///   sauté : la contrainte d'exclusion ne doit jamais faire échouer la réinitialisation.</item>
/// <item>Supprime les changements de statut mémorisés des RDV de démo (restauration impossible après un recalage). Le
///   journal d'audit n'est jamais touché : il est en ajout seul, et ses entrées gardent le libellé de leur époque.</item>
/// <item>Idempotente : si les RDV de démo présents sont déjà à leur place de la semaine courante, rien n'est écrit
///   (sauf <c>forcer</c>).</item>
/// </list>
/// Pour regénérer le fichier après une modification de lib/demo.ts : voir docs/hebergement.md (« Démo hébergée »).
/// </summary>
public sealed partial class ReinitialisationDemo(CliniRdvDbContext db, TimeProvider horloge, IOptions<OptionsDemo> options,
    ILogger<ReinitialisationDemo> journal)
{
    private const string Ressource = "CliniRdv.Demo.rendez-vous-demo.json";

    private static readonly JsonSerializerOptions OptionsJson = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    /// <summary>Fiches médecins de démonstration, par leur identifiant dans le front.</summary>
    private static readonly Dictionary<string, Guid> MedecinsDemo = new(StringComparer.Ordinal)
    {
        ["m-np"] = SeedDemo.IdNGuessan,
        ["m-km"] = SeedDemo.IdKone,
        ["m-bf"] = SeedDemo.IdBamba,
        ["m-yk"] = SeedDemo.IdYao,
        ["m-kd"] = SeedDemo.IdKambire,
        ["m-ec"] = SeedDemo.IdEhui,
    };

    /// <summary>Les RDV de démo du front, dans l'ordre du fichier.</summary>
    public static IReadOnlyList<LigneRdvDemo> Lignes { get; } = Charger();

    /// <summary>
    /// Identifiant fixe d'un RDV de démo, lisible : le suffixe de l'id du front en hexadécimal ASCII
    /// (r-g063 → « g063 » → <c>0193f7a0-0002-7000-8000-000067303633</c>).
    /// </summary>
    public static Guid IdRdv(string idFront)
    {
        ArgumentNullException.ThrowIfNull(idFront);
        var suffixe = idFront.StartsWith("r-", StringComparison.Ordinal) ? idFront[2..] : idFront;
        var hexa = string.Concat(suffixe.Select(c => ((int)c).ToString("x2", CultureInfo.InvariantCulture)));
        return new Guid($"0193f7a0-0002-7000-8000-{hexa.PadLeft(12, '0')}");
    }

    /// <summary>p-087 → <see cref="SeedDemo.IdPatient"/>(87).</summary>
    public static Guid IdPatient(string idFront)
    {
        ArgumentNullException.ThrowIfNull(idFront);
        return SeedDemo.IdPatient(int.Parse(idFront[2..], NumberStyles.None, CultureInfo.InvariantCulture));
    }

    public static Guid IdMedecin(string idFront) => MedecinsDemo[idFront];

    /// <summary>Identifiants de tous les RDV de démo.</summary>
    public static IReadOnlyList<Guid> IdsRdv { get; } = [.. Lignes.Select(l => IdRdv(l.Id))];

    public async Task<ResultatReinitialisationDemo> ExecuterAsync(bool forcer, CancellationToken ct = default)
    {
        if (!options.Value.Activer) return new ResultatReinitialisationDemo.DemoInactive();
        if (!await DonneesPresentesAsync(ct)) return new ResultatReinitialisationDemo.DonneesAbsentes();

        var maintenant = horloge.GetUtcNow();
        var decalage = ReglesDemo.Decalage(maintenant);
        var ids = IdsRdv;
        var attendus = Lignes.ToDictionary(l => IdRdv(l.Id), l => l.Debut + decalage);
        var presents = await db.RendezVous.AsNoTracking().Where(r => ids.Contains(r.Id)).Select(r => new { r.Id, r.Debut }).ToListAsync(ct);
        if (!forcer && presents.Count > 0 && presents.All(p => attendus[p.Id] == p.Debut))
            return new ResultatReinitialisationDemo.DejaCalee(presents.Count);

        for (var tentative = 1; ; tentative++)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await db.ChangementsStatutRdv.Where(c => ids.Contains(c.RendezVousId)).ExecuteDeleteAsync(ct);
            await db.RendezVous.Where(r => ids.Contains(r.Id)).ExecuteDeleteAsync(ct);

            var debutMin = Lignes.Min(l => l.Debut) + decalage;
            var finMax = Lignes.Max(l => l.Fin) + decalage;
            var utilisateurs = await db.RendezVous.AsNoTracking()
                .Where(r => r.Statut != StatutRdv.Annule && r.Debut < finMax && r.Fin > debutMin)
                .ToListAsync(ct);

            var crees = new List<Rdv>();
            var sautes = 0;
            foreach (var ligne in Lignes)
            {
                var rdv = Recaler(ligne, decalage, maintenant);
                if (rdv.Statut != StatutRdv.Annule && utilisateurs.Any(u =>
                        (u.MedecinId == rdv.MedecinId || u.PatientId == rdv.PatientId) && ReglesCreneau.Chevauche(u, rdv.Debut, rdv.Fin)))
                {
                    sautes++;
                    continue;
                }
                crees.Add(rdv);
            }
            db.RendezVous.AddRange(crees);
            try
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException && ErreursPostgres.EstCourseReservation(ex) && tentative < 2)
            {
                // Un utilisateur a pris un créneau pendant la réinitialisation : on recommence, en le voyant cette fois.
                db.ChangeTracker.Clear();
                continue;
            }
            var lundi = ReglesDemo.Lundi(JourClinique.Jour(maintenant));
            RdvRecales(journal, crees.Count, lundi, sautes);
            return new ResultatReinitialisationDemo.Reinitialisee(crees.Count, sautes, lundi);
        }
    }

    /// <summary>Le RDV de démo décalé, statut recalé, sans arrivée ; <c>creeLe</c> jamais dans le futur.</summary>
    public static Rdv Recaler(LigneRdvDemo ligne, TimeSpan decalage, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(ligne);
        var debut = ligne.Debut + decalage;
        var fin = ligne.Fin + decalage;
        var creeLe = ligne.CreeLe + decalage;
        var statut = ReglesDemo.StatutRecale(ligne.Statut, fin, maintenant, ligne.Id);
        return new Rdv
        {
            Id = IdRdv(ligne.Id),
            PatientId = IdPatient(ligne.Patient),
            MedecinId = IdMedecin(ligne.Medecin),
            Debut = debut,
            Fin = fin,
            Motif = ligne.Motif,
            Precisions = ligne.Precisions,
            Statut = statut,
            MotifAnnulation = statut == StatutRdv.Annule ? ligne.MotifAnnulation : null,
            CommentaireAnnulation = statut == StatutRdv.Annule ? ligne.CommentaireAnnulation : null,
            RappelSms = ligne.RappelSms,
            CreePar = ligne.CreePar,
            CreeLe = creeLe < maintenant ? creeLe : maintenant,
        };
    }

    /// <summary>Les six fiches et les patients de démonstration utilisés par les RDV existent-ils ?</summary>
    private async Task<bool> DonneesPresentesAsync(CancellationToken ct)
    {
        var medecins = MedecinsDemo.Values.ToList();
        var patients = Lignes.Select(l => IdPatient(l.Patient)).Distinct().ToList();
        return await db.Medecins.CountAsync(m => medecins.Contains(m.Id), ct) == medecins.Count
            && await db.Patients.CountAsync(p => patients.Contains(p.Id), ct) == patients.Count;
    }

    private static List<LigneRdvDemo> Charger()
    {
        using var flux = typeof(ReinitialisationDemo).Assembly.GetManifestResourceStream(Ressource)
            ?? throw new InvalidOperationException($"Ressource {Ressource} absente de l'assemblage.");
        return JsonSerializer.Deserialize<List<LigneRdvDemo>>(flux, OptionsJson)
            ?? throw new InvalidOperationException($"Ressource {Ressource} illisible.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Démo : {Crees} RDV recalés sur la semaine du {Lundi:yyyy-MM-dd} ({Sautes} sautés : créneau tenu par un RDV d'utilisateur).")]
    private static partial void RdvRecales(ILogger journal, int crees, DateOnly lundi, int sautes);
}
