using System.Globalization;
using System.Linq.Expressions;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Medecins;

/// <summary>
/// Cas d'usage des fiches médecins (docs/api/regles-medecins.md) : lecture selon le rôle, création, modification
/// avec contrôle de version et RDV à reprogrammer. Les contrôles de forme (id, If-Match, corps) sont faits avant, par
/// l'endpoint ; les rôles autorisés, par les politiques d'autorisation. Durée de vie « scoped ».
/// </summary>
public sealed class ServiceMedecins(CliniRdvDbContext db, ISourceRendezVousMedecin rendezVous, TimeProvider horloge)
{
    /// <summary>
    /// Fiches (filtrées) avec leur compte rattaché : sous-requête sur <c>utilisateurs.medecin_id</c> (index unique).
    /// Le filtre s'applique avant la projection : EF Core ne sait pas traduire un <c>Where</c> posé sur un objet construit.
    /// </summary>
    private IQueryable<MedecinLu> Fiches(Expression<Func<Medecin, bool>> filtre) =>
        db.Medecins.AsNoTracking().Where(filtre).Select(m => new MedecinLu(m,
            db.Utilisateurs.Where(u => u.MedecinId == m.Id).Select(u => (Guid?)u.Id).FirstOrDefault()));

    /// <summary>Fiche rattachée au compte connecté, ou <c>null</c> (le périmètre d'un médecin vient de son compte, jamais d'un paramètre).</summary>
    private Task<Guid?> FicheDuCompteAsync(Guid utilisateurId, CancellationToken ct) =>
        db.Utilisateurs.Where(u => u.Id == utilisateurId).Select(u => u.MedecinId).SingleOrDefaultAsync(ct);

    /// <summary>Secrétaire et Admin : toutes les fiches, actives et inactives, triées par nom puis prénoms. Médecin : la sienne.</summary>
    public async Task<ResultatListeMedecins> ListerAsync(Acteur acteur, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        Expression<Func<Medecin, bool>> filtre = _ => true;
        if (acteur.Role == Role.Medecin)
        {
            if (await FicheDuCompteAsync(acteur.Id, ct) is not { } moi) return new ResultatListeMedecins.AccesRefuse();
            filtre = m => m.Id == moi;
        }
        var fiches = await Fiches(filtre).ToListAsync(ct);
        // Tri en mémoire avec la collation française (quelques dizaines de fiches au plus).
        return new ResultatListeMedecins.Liste([.. fiches
            .OrderBy(f => f.Medecin.Nom, Noms.Francais)
            .ThenBy(f => f.Medecin.Prenoms, Noms.Francais)]);
    }

    /// <summary>Ordre : périmètre du médecin (403) → existence (404).</summary>
    public async Task<ResultatLectureMedecin> LireAsync(Acteur acteur, Guid id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        if (acteur.Role == Role.Medecin && await FicheDuCompteAsync(acteur.Id, ct) != id)
            return new ResultatLectureMedecin.AccesRefuse();
        var fiche = await Fiches(m => m.Id == id).SingleOrDefaultAsync(ct);
        return fiche is null ? new ResultatLectureMedecin.Introuvable() : new ResultatLectureMedecin.Trouve(fiche);
    }

    /// <summary>Nouvelle fiche, sans compte rattaché, journalisée avec la valeur de chaque champ renseigné.</summary>
    public async Task<MedecinLu> CreerAsync(Acteur acteur, DonneesMedecin donnees, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var maintenant = horloge.GetUtcNow();
        var medecin = Medecin.Creer(donnees, maintenant);
        db.Medecins.Add(medecin);
        var (changements, _) = FormatMedecin.Diff(null, donnees);
        await JournaliserAsync(acteur, medecin, maintenant, TypeAudit.Creation, FormatMedecin.ActionAudit(creation: true, 0), changements, [], ct);
        await db.SaveChangesAsync(ct);
        return new MedecinLu(medecin, null);
    }

    /// <summary>
    /// Suite de l'ordre des contrôles (regles-medecins.md § 6), après 401/403/400 : 404 → 409 version (précondition
    /// If-Match, avant les règles métier) → 409 RDV à reprogrammer (sauf s'ils sont tous confirmés) → fiche inchangée
    /// (200 sans journal) → modification journalisée. Aucun RDV n'est jamais annulé ni déplacé.
    /// </summary>
    public async Task<ResultatModificationMedecin> ModifierAsync(Acteur acteur, Guid id, string versionAttendue, DonneesMedecin donnees,
        IReadOnlyCollection<string> rdvConfirmes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        ArgumentNullException.ThrowIfNull(donnees);
        // Verrou exclusif sur la fiche jusqu'à la fin de la transaction : une prise ou une reprogrammation de RDV en cours
        // (verrou partagé, ServiceRendezVous) finit d'abord, et ses RDV sont lus ci-dessous ; une prise qui arrive ensuite
        // attend, puis lit les nouveaux horaires. Aucun RDV pris entre la lecture et l'écriture ne passe inaperçu.
        // Read Committed suffit : chaque requête qui suit le verrou voit les données validées à jour.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM medecins WHERE id = {id} FOR UPDATE", ct);
        var medecin = await db.Medecins.SingleOrDefaultAsync(m => m.Id == id, ct);
        if (medecin is null) return new ResultatModificationMedecin.Introuvable();
        if (medecin.Version.ToString(CultureInfo.InvariantCulture) != versionAttendue) return new ResultatModificationMedecin.VersionPerimee();

        var maintenant = horloge.GetUtcNow();
        var avant = medecin.Donnees();
        var rdvs = await rendezVous.PlanifiesAVenirAsync(id, maintenant, ct);
        var signales = ReglesReprogrammation.NouveauxAReprogrammer(id, avant, donnees, rdvs, maintenant);
        if (!ReglesReprogrammation.Confirmee(signales, rdvConfirmes))
            return new ResultatModificationMedecin.RdvAReprogrammer(signales, avant.Actif && !donnees.Actif);

        var utilisateurId = await db.Utilisateurs.Where(u => u.MedecinId == id).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);
        var (changements, inchanges) = FormatMedecin.Diff(avant, donnees);
        if (changements.Count == 0) return new ResultatModificationMedecin.Enregistree(new MedecinLu(medecin, utilisateurId), Modifiee: false);

        medecin.Appliquer(donnees);
        if (signales.Count > 0) changements.Add(FormatMedecin.LigneRdvConfirmes(signales));
        await JournaliserAsync(acteur, medecin, maintenant, TypeAudit.Modification,
            FormatMedecin.ActionAudit(creation: false, signales.Count), changements, inchanges, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Modifiée sur un autre poste entre la lecture et l'écriture : le xmin lu ne correspond plus (UPDATE … WHERE xmin = …).
            return new ResultatModificationMedecin.VersionPerimee();
        }
        return new ResultatModificationMedecin.Enregistree(new MedecinLu(medecin, utilisateurId), Modifiee: true);
    }

    /// <summary>RDV à reprogrammer, calculés à chaque lecture (aucun drapeau stocké).</summary>
    public async Task<ResultatAReprogrammer> AReprogrammerAsync(Guid id, CancellationToken ct)
    {
        var medecin = await db.Medecins.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id, ct);
        if (medecin is null) return new ResultatAReprogrammer.Introuvable();
        var maintenant = horloge.GetUtcNow();
        var rdvs = await rendezVous.PlanifiesAVenirAsync(id, maintenant, ct);
        return new ResultatAReprogrammer.Liste(ReglesReprogrammation.AReprogrammer(id, medecin.Actif, medecin.Horaires, rdvs, maintenant));
    }

    private async Task JournaliserAsync(Acteur acteur, Medecin medecin, DateTimeOffset maintenant, TypeAudit type, string action,
        List<ChangementChamp> changements, List<ChampInchange> inchanges, CancellationToken ct)
    {
        var auteur = await db.Utilisateurs.AsNoTracking().SingleAsync(u => u.Id == acteur.Id, ct);
        var entree = EntreeAudit.Par(auteur, maintenant, type, action, TypeEntite.Medecin, medecin.Id.ToString(),
            FormatMedecin.LibelleAudit(medecin.Nom, medecin.Prenoms, medecin.Specialite), acteur.AdresseIp);
        entree.Changements = changements;
        entree.ChampsInchanges = inchanges;
        db.JournalAudit.Add(entree);
    }
}
