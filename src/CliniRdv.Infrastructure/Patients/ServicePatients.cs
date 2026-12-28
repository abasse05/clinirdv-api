using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Patients;

/// <summary>
/// Cas d'usage des dossiers patients (docs/api/regles-patients.md) : liste avec recherche et pagination, fiche,
/// historique, création et modification avec contrôle des doublons possibles. Les contrôles de forme (id, If-Match,
/// corps, paramètres) sont faits avant, par l'endpoint ; les rôles autorisés à écrire, par les politiques.
/// Durée de vie « scoped ».
/// </summary>
public sealed class ServicePatients(CliniRdvDbContext db, ISourceRendezVousPatient rendezVous, TimeProvider horloge)
{
    /// <summary>Caractère d'échappement des motifs LIKE : un « % » ou un « _ » tapé dans la recherche reste un caractère.</summary>
    private const string Echappement = "\\";

    /// <summary>Périmètre de l'appelant : tous les dossiers, ou ceux d'un médecin (sa fiche vient de son compte, jamais d'un paramètre).</summary>
    private sealed record Perimetre(bool Refuse, Guid? MedecinId);

    private async Task<Perimetre> PerimetreAsync(Acteur acteur, CancellationToken ct)
    {
        if (acteur.Role != Role.Medecin) return new Perimetre(false, null);
        var fiche = await db.Utilisateurs.Where(u => u.Id == acteur.Id).Select(u => u.MedecinId).SingleOrDefaultAsync(ct);
        return fiche is null ? new Perimetre(true, null) : new Perimetre(false, fiche);
    }

    /// <summary>
    /// GET /patients : <c>totalDossiers</c> et <c>nouveauxCeMois</c> sur tout le périmètre, <c>total</c> sur la recherche,
    /// puis la page triée par nom, prénoms (collation <c>fr_base</c> : sans accent ni casse) et numéro de dossier.
    /// Tout est fait par PostgreSQL (index trigramme pour la recherche) : seule la page est chargée.
    /// </summary>
    public async Task<ResultatListePatients> ListerAsync(Acteur acteur, string? recherche, int page, int taille, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var perimetre = await PerimetreAsync(acteur, ct);
        if (perimetre.Refuse) return new ResultatListePatients.AccesRefuse();

        var dossiers = db.Patients.AsNoTracking();
        if (perimetre.MedecinId is { } medecinId)
        {
            var ids = await rendezVous.PatientsDuMedecinAsync(medecinId, ct);
            dossiers = dossiers.Where(p => ids.Contains(p.Id));     // → id = ANY(@ids)
        }

        var maintenant = horloge.GetUtcNow();
        var jour = JourClinique.Jour(maintenant);
        var debutMois = new DateTimeOffset(jour.Year, jour.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var debutMoisSuivant = debutMois.AddMonths(1);
        var totalDossiers = await dossiers.CountAsync(ct);
        var nouveauxCeMois = await dossiers.CountAsync(p => p.CreeLe >= debutMois && p.CreeLe < debutMoisSuivant, ct);

        var trouves = Filtrer(dossiers, ReglesPatients.AnalyserRecherche(recherche));
        var total = await trouves.CountAsync(ct);
        var patients = await trouves
            .OrderBy(p => p.Nom).ThenBy(p => p.Prenoms).ThenBy(p => p.Numero)
            .Skip((page - 1) * taille).Take(taille)
            .ToListAsync(ct);

        var rdvs = patients.Count == 0
            ? []
            : await rendezVous.RendezVousDesPatientsAsync([.. patients.Select(p => p.Id)], perimetre.MedecinId, ct);
        var parPatient = rdvs.ToLookup(r => r.PatientId);
        var items = patients.Select(p =>
        {
            var (dernier, prochain) = ReglesPatients.Reperes(parPatient[p.Id], maintenant);
            return new PatientListe(p, dernier, prochain);
        }).ToList();
        return new ResultatListePatients.Page(new PagePatients(items, total, page, taille, totalDossiers, nouveauxCeMois));
    }

    /// <summary>
    /// Traduction SQL de la recherche :
    /// <list type="bullet">
    /// <item>chiffres : <c>telephone LIKE '+225%0708%'</c> (la suite doit se trouver dans le numéro local) ;</item>
    /// <item>mots : un <c>recherche LIKE '% kou%'</c> par mot (début d'un mot, n'importe quel ordre).</item>
    /// </list>
    /// </summary>
    private static IQueryable<Patient> Filtrer(IQueryable<Patient> dossiers, RecherchePatient recherche)
    {
        switch (recherche)
        {
            case RecherchePatient.Aucun:
                return dossiers.Where(_ => false);
            case RecherchePatient.Chiffres c:
                var motifTelephone = $"+225%{c.Suite}%";
                return dossiers.Where(p => EF.Functions.Like(p.Telephone, motifTelephone));
            case RecherchePatient.Mots m:
                foreach (var mot in m.Debuts)
                {
                    var motif = $"% {EchapperLike(mot)}%";
                    dossiers = dossiers.Where(p => EF.Functions.Like(p.Recherche, motif, Echappement));
                }
                return dossiers;
            default:
                return dossiers;
        }
    }

    private static string EchapperLike(string texte) =>
        texte.Replace(Echappement, Echappement + Echappement, StringComparison.Ordinal)
            .Replace("%", Echappement + "%", StringComparison.Ordinal)
            .Replace("_", Echappement + "_", StringComparison.Ordinal);

    /// <summary>GET /patients/{id}. Ordre : existence (404) → périmètre du médecin (403), comme le BFF.</summary>
    public async Task<ResultatLecturePatient> LireAsync(Acteur acteur, Guid id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var patient = await db.Patients.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        if (patient is null) return new ResultatLecturePatient.Introuvable();
        var (refuse, _) = await RdvDansPerimetreAsync(acteur, id, ct);
        return refuse ? new ResultatLecturePatient.AccesRefuse() : new ResultatLecturePatient.Trouve(patient);
    }

    /// <summary>
    /// GET /patients/{id}/historique. Ordre : 404 → 403 (périmètre). RDV tous statuts, du plus récent au plus ancien,
    /// limités à <paramref name="taille"/> ; dernière visite cherchée parmi tous les RDV du périmètre.
    /// </summary>
    public async Task<ResultatHistoriquePatient> HistoriqueAsync(Acteur acteur, Guid id, int taille, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var patient = await db.Patients.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        if (patient is null) return new ResultatHistoriquePatient.Introuvable();
        var (refuse, rdvs) = await RdvDansPerimetreAsync(acteur, id, ct);
        if (refuse) return new ResultatHistoriquePatient.AccesRefuse();
        var tries = ReglesPatients.TrierHistorique(rdvs);
        return new ResultatHistoriquePatient.Trouve(new HistoriquePatient(patient,
            ReglesPatients.DerniereVisite(tries, horloge.GetUtcNow()), [.. tries.Take(taille)]));
    }

    /// <summary>
    /// RDV du patient visibles par l'appelant. Un médecin n'a accès au dossier que s'il a au moins un RDV avec ce
    /// patient (<c>perimetrePatient</c> du BFF) ; un compte Médecin sans fiche, jamais.
    /// </summary>
    private async Task<(bool Refuse, IReadOnlyList<RdvDuPatient> Rdvs)> RdvDansPerimetreAsync(Acteur acteur, Guid id, CancellationToken ct)
    {
        var perimetre = await PerimetreAsync(acteur, ct);
        if (perimetre.Refuse) return (true, []);
        var rdvs = await rendezVous.RendezVousDesPatientsAsync([id], perimetre.MedecinId, ct);
        return (perimetre.MedecinId is not null && rdvs.Count == 0, rdvs);
    }

    /// <summary>
    /// POST /patients : 409 doublon possible sauf si tous les doublons détectés sont confirmés, sinon création
    /// journalisée (chaque champ renseigné, plus la ligne « Doublon possible confirmé » s'il y a lieu).
    /// </summary>
    public async Task<ResultatCreationPatient> CreerAsync(Acteur acteur, DonneesPatient donnees, IReadOnlyCollection<string> doublonsConfirmes,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        ArgumentNullException.ThrowIfNull(donnees);
        var doublons = ReglesPatients.DetecterDoublons(donnees, await CandidatsDoublonsAsync(donnees, ct));
        if (!ReglesPatients.DoublonsConfirmes(doublons, doublonsConfirmes)) return new ResultatCreationPatient.DoublonPossible(doublons);

        var maintenant = horloge.GetUtcNow();
        var auteur = await db.Utilisateurs.AsNoTracking().SingleAsync(u => u.Id == acteur.Id, ct);
        var patient = Patient.Creer(donnees, auteur.NomComplet, maintenant);
        // Numéro tiré de la séquence avant l'insertion : le libellé du journal (« · n° P-00713 ») part dans la même transaction.
        patient.Numero = await ProchainNumeroAsync(ct);
        db.Patients.Add(patient);
        var (changements, _) = FormatPatient.Diff(null, donnees);
        Journaliser(auteur, acteur, patient, maintenant, TypeAudit.Creation, changements, [], doublons);
        await db.SaveChangesAsync(ct);
        return new ResultatCreationPatient.Cree(patient);
    }

    /// <summary>
    /// PATCH /patients/{id}, suite de l'ordre des contrôles après 401/403/400 : 404 → 409 version (précondition If-Match)
    /// → 409 doublon possible (seulement si téléphone, nom, prénoms ou date de naissance changent ; le patient lui-même
    /// est exclu) → dossier inchangé (200, même version, sans journal) → modification journalisée.
    /// </summary>
    public async Task<ResultatModificationPatient> ModifierAsync(Acteur acteur, Guid id, string versionAttendue, ModificationPatient modification,
        IReadOnlyCollection<string> doublonsConfirmes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        ArgumentNullException.ThrowIfNull(modification);
        var patient = await db.Patients.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (patient is null) return new ResultatModificationPatient.Introuvable();
        if (patient.VersionTexte != versionAttendue) return new ResultatModificationPatient.VersionPerimee();

        var avant = patient.Donnees();
        var apres = modification.AppliquerA(avant);
        var doublons = ReglesPatients.DoitControlerDoublons(avant, apres)
            ? ReglesPatients.DetecterDoublons(apres, await CandidatsDoublonsAsync(apres, ct), id)
            : [];
        if (!ReglesPatients.DoublonsConfirmes(doublons, doublonsConfirmes)) return new ResultatModificationPatient.DoublonPossible(doublons);

        var (changements, inchanges) = FormatPatient.Diff(avant, apres);
        if (changements.Count == 0) return new ResultatModificationPatient.Enregistre(patient, Modifie: false);

        patient.Appliquer(apres);
        var maintenant = horloge.GetUtcNow();
        var auteur = await db.Utilisateurs.AsNoTracking().SingleAsync(u => u.Id == acteur.Id, ct);
        Journaliser(auteur, acteur, patient, maintenant, TypeAudit.Modification, changements, inchanges, doublons);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Modifié sur un autre poste entre la lecture et l'écriture : le xmin lu ne correspond plus (UPDATE … WHERE xmin = …).
            return new ResultatModificationPatient.VersionPerimee();
        }
        return new ResultatModificationPatient.Enregistre(patient, Modifie: true);
    }

    /// <summary>
    /// Candidats aux doublons, par les deux index (<c>telephone</c>, <c>cle_identite</c>) ; la règle pure décide ensuite
    /// des motifs et de l'ordre. Le téléphone est toujours stocké en E.164 : l'égalité suffit.
    /// </summary>
    private async Task<List<PatientExistant>> CandidatsDoublonsAsync(DonneesPatient dossier, CancellationToken ct)
    {
        var cle = ReglesPatients.CleIdentite(dossier.Nom, dossier.Prenoms, dossier.DateNaissance);
        return await db.Patients.AsNoTracking()
            .Where(p => p.Telephone == dossier.Telephone || p.CleIdentite == cle)
            .Select(p => new PatientExistant(p.Id, p.Numero, p.Nom, p.Prenoms, p.Sexe, p.DateNaissance, p.Telephone))
            .ToListAsync(ct);
    }

    private async Task<int> ProchainNumeroAsync(CancellationToken ct)
    {
        var numeros = await db.Database
            .SqlQuery<int>($"SELECT nextval(pg_get_serial_sequence('patients', 'numero'))::int AS \"Value\"")
            .ToListAsync(ct);
        return numeros[0];
    }

    private void Journaliser(Utilisateur auteur, Acteur acteur, Patient patient, DateTimeOffset maintenant, TypeAudit type,
        List<ChangementChamp> changements, List<ChampInchange> inchanges, IReadOnlyList<Doublon> doublons)
    {
        if (doublons.Count > 0) changements.Add(FormatPatient.LigneDoublons(doublons));
        var entree = EntreeAudit.Par(auteur, maintenant, type, FormatPatient.ActionAudit(type == TypeAudit.Creation, doublons.Count > 0),
            TypeEntite.Patient, patient.Id.ToString(), FormatPatient.LibelleAudit(patient.Nom, patient.Prenoms, patient.Numero), acteur.AdresseIp);
        entree.Changements = changements;
        entree.ChampsInchanges = inchanges;
        db.JournalAudit.Add(entree);
    }
}
