using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Infrastructure.Persistance;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.RendezVous;

/// <summary>
/// Cas d'usage des rendez-vous (docs/api/regles-rendez-vous.md) : liste, lecture, créneaux d'un jour, prise,
/// reprogrammation, arrivée, statut, annulation, restauration. Les contrôles de forme (id, If-Match, corps) sont faits
/// avant, par l'endpoint ; les rôles, par les politiques. Ici : 404 → 403 périmètre → 409 version → 409 état → créneau.
/// Durée de vie « scoped ».
/// <para>
/// <b>Concurrence.</b> Trois protections, du plus fin au plus sûr :
/// <list type="number">
/// <item><c>If-Match</c> et <c>xmin</c> : une modification part de la version lue, sinon 409 <c>version-perimee</c> ;</item>
/// <item>verrou partagé sur la fiche du médecin (<c>FOR SHARE</c>) pendant la prise et la reprogrammation : une
///   modification d'horaires (<c>FOR UPDATE</c>, <c>ServiceMedecins</c>) attend la fin de la prise, puis voit le RDV ;</item>
/// <item>verrous consultatifs de transaction sur le médecin et sur le patient (<see cref="VerrouillerAsync"/>) : deux
///   écritures qui visent le même médecin ou le même patient passent l'une après l'autre, et la seconde voit le RDV de
///   la première (409 propre) ;</item>
/// <item>contraintes d'exclusion de PostgreSQL : deux RDV qui se chevauchent pour le même médecin ou le même patient
///   ne peuvent pas être enregistrés, quel que soit le chemin d'écriture (garantie finale).</item>
/// </list>
/// </para>
/// </summary>
public sealed class ServiceRendezVous(CliniRdvDbContext db, TimeProvider horloge)
{
    /// <summary>
    /// Tentatives d'écriture quand la base tranche une course (contrainte d'exclusion ou interblocage) : la suivante
    /// relit l'état validé et, presque toujours, refuse proprement (409).
    /// </summary>
    private const int TentativesMax = 4;

    /* ------------------------------------------------------------------ */
    /* Lectures                                                            */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// GET /rendez-vous : RDV dont le début tombe entre <paramref name="du"/> et <paramref name="au"/> inclus (heure
    /// d'Abidjan), tous statuts, triés par début puis identifiant. Secrétaire et Admin : tous les médecins, ou celui de
    /// <paramref name="medecinId"/>. Médecin : les siens ; un autre <paramref name="medecinId"/> → refus (403).
    /// </summary>
    public async Task<ResultatListeRdv> ListerAsync(Acteur acteur, DateOnly du, DateOnly au, Guid? medecinId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var perimetre = await PerimetreAsync(acteur, ct);
        if (perimetre.Refuse || (perimetre.MedecinId is { } moi && medecinId is { } demande && demande != moi))
            return new ResultatListeRdv.AccesRefuse();
        var filtre = perimetre.MedecinId ?? medecinId;
        var debut = Minuit(du);
        var fin = Minuit(au.AddDays(1));
        var rdvs = db.RendezVous.AsNoTracking().Where(r => r.Debut >= debut && r.Debut < fin);
        if (filtre is { } id) rdvs = rdvs.Where(r => r.MedecinId == id);
        var lus = await Lus(rdvs).ToListAsync(ct);
        return new ResultatListeRdv.Liste([.. lus.OrderBy(l => l.Rdv.Debut).ThenBy(l => l.Rdv.Id.ToString(), StringComparer.Ordinal)]);
    }

    /// <summary>GET /rendez-vous/{id}. Ordre : 404 → 403 (un médecin ne lit que ses RDV), comme le BFF.</summary>
    public async Task<ResultatLectureRdv> LireAsync(Acteur acteur, Guid id, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var lu = await Lus(db.RendezVous.AsNoTracking().Where(r => r.Id == id)).SingleOrDefaultAsync(ct);
        if (lu is null) return new ResultatLectureRdv.Introuvable();
        return await HorsPerimetreAsync(acteur, lu.Rdv, ct) ? new ResultatLectureRdv.AccesRefuse() : new ResultatLectureRdv.Trouve(lu);
    }

    /// <summary>
    /// GET /medecins/{id}/creneaux?date= : la grille du jour, libre ou prise (<c>creneauxDuJour</c>), passés compris.
    /// Ordre : 403 (fiche d'un confrère, comme la lecture d'une fiche) → 404 → 422 médecin inactif.
    /// </summary>
    public async Task<ResultatCreneaux> CreneauxAsync(Acteur acteur, Guid medecinId, DateOnly jour, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var perimetre = await PerimetreAsync(acteur, ct);
        if (perimetre.Refuse || (perimetre.MedecinId is { } moi && moi != medecinId)) return new ResultatCreneaux.AccesRefuse();
        var medecin = await db.Medecins.AsNoTracking().SingleOrDefaultAsync(m => m.Id == medecinId, ct);
        if (medecin is null) return new ResultatCreneaux.Introuvable();
        if (!medecin.Actif) return new ResultatCreneaux.MedecinInactif();
        var debut = Minuit(jour);
        var fin = Minuit(jour.AddDays(1));
        var rdvs = await db.RendezVous.AsNoTracking()
            .Where(r => r.MedecinId == medecinId && r.Statut != StatutRdv.Annule && r.Debut < fin && r.Fin > debut)
            .ToListAsync(ct);
        return new ResultatCreneaux.Liste(ReglesCreneau.CreneauxDuJour(medecin, jour, rdvs));
    }

    /* ------------------------------------------------------------------ */
    /* Prise et reprogrammation                                            */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// POST /rendez-vous (§ 12), après la validation du corps : 400 patient inconnu → 400 médecin inconnu → 422 créneau
    /// invalide → 409 créneau pris (journalisé, avec les 3 prochains créneaux libres) → 409 patient indisponible →
    /// création journalisée.
    /// </summary>
    public async Task<ResultatPrise> PrendreAsync(Acteur acteur, DemandeRdv demande, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        ArgumentNullException.ThrowIfNull(demande);
        var patient = await db.Patients.AsNoTracking().Where(p => p.Id == demande.PatientId)
            .Select(p => new PatientResume(p.Id, p.Nom, p.Prenoms, p.Telephone, p.Sexe, p.DateNaissance))
            .SingleOrDefaultAsync(ct);
        if (patient is null) return new ResultatPrise.PatientInconnu();
        if (!await db.Medecins.AnyAsync(m => m.Id == demande.MedecinId, ct)) return new ResultatPrise.MedecinInconnu();
        var auteur = await AuteurAsync(acteur, ct);

        for (var tentative = 1; ; tentative++)
        {
            var maintenant = horloge.GetUtcNow();
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var medecin = await VerrouillerAsync(demande.MedecinId, patient.Id, ct);
            if (await ControlerCreneauAsync(auteur, acteur, medecin, patient.Id, demande.Debut, null, maintenant, ct) is { } refus)
            {
                await transaction.CommitAsync(ct);    // la ligne « Conflit de créneau » du journal
                return new ResultatPrise.CreneauRefuse(refus);
            }

            var rdv = new Rdv
            {
                PatientId = patient.Id,
                MedecinId = medecin.Id,
                Debut = demande.Debut,
                Fin = ReglesCreneau.Fin(medecin, demande.Debut),
                Motif = demande.Motif,
                Precisions = demande.Precisions,
                RappelSms = demande.RappelSms,
                CreePar = auteur.NomComplet,
                CreeLe = maintenant,
            };
            db.RendezVous.Add(rdv);
            Journaliser(auteur, acteur, rdv, patient, maintenant, TypeAudit.Creation, "Création de RDV",
            [
                Changement("creneau", "Créneau", null, FormatRdv.Creneau(rdv.Debut, rdv.Fin)),
                Changement("medecin", "Médecin", null, FormatMedecin.LibelleAudit(medecin.Nom, medecin.Prenoms, medecin.Specialite)),
                Changement("motif", "Motif", null, rdv.Motif),
                Changement("precisions", "Précisions", null, rdv.Precisions),
                Changement("rappelSms", "Rappel SMS demandé", null, FormatRdv.OuiNon(rdv.RappelSms)),
            ]);
            try
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return new ResultatPrise.Cree(new RdvLu(rdv, patient, Resume(medecin)));
            }
            catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException && ErreursPostgres.EstCourseReservation(ex)
                && tentative < TentativesMax)
            {
                // Une requête simultanée a pris le créneau entre le contrôle et l'écriture : la contrainte d'exclusion (ou
                // l'interblocage qu'elle peut provoquer) a tranché. On recommence sur une transaction neuve ; le contrôle
                // verra l'autre RDV et refusera.
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// PATCH /rendez-vous/{id}/creneau (§ 13) : 404 → 409 version → 409 état (<c>refusReprogrammation</c>) → 422
    /// <c>creneau-identique</c> → contrôles de la prise, le RDV déplacé étant exclu → déplacement journalisé.
    /// </summary>
    public async Task<ResultatModificationRdv> ReprogrammerAsync(Acteur acteur, Guid id, string versionAttendue, DateTimeOffset debut,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var auteur = await AuteurAsync(acteur, ct);
        for (var tentative = 1; ; tentative++)
        {
            var lu = await Lus(db.RendezVous.Where(r => r.Id == id)).SingleOrDefaultAsync(ct);
            if (lu is null) return new ResultatModificationRdv.Introuvable();
            var rdv = lu.Rdv;
            if (rdv.VersionTexte != versionAttendue) return new ResultatModificationRdv.VersionPerimee();
            var maintenant = horloge.GetUtcNow();
            if (ReglesRdv.RefusReprogrammation(rdv, maintenant) is { } etat) return new ResultatModificationRdv.EtatIncompatible(etat);
            if (debut == rdv.Debut) return new ResultatModificationRdv.CreneauRefuse(new RefusCreneau.Invalide(RaisonRefus.CreneauIdentique));

            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            var medecin = await VerrouillerAsync(rdv.MedecinId, rdv.PatientId, ct);
            if (await ControlerCreneauAsync(auteur, acteur, medecin, rdv.PatientId, debut, rdv.Id, maintenant, ct) is { } refus)
            {
                await transaction.CommitAsync(ct);
                return new ResultatModificationRdv.CreneauRefuse(refus);
            }

            var avant = FormatRdv.Creneau(rdv.Debut, rdv.Fin);
            rdv.Deplacer(debut, ReglesCreneau.Fin(medecin, debut));
            Journaliser(auteur, acteur, rdv, lu.Patient, maintenant, TypeAudit.Modification, "Reprogrammation de RDV",
                [Changement("creneau", "Créneau", avant, FormatRdv.Creneau(rdv.Debut, rdv.Fin))]);
            try
            {
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return new ResultatModificationRdv.Modifie(lu with { Medecin = Resume(medecin) });
            }
            catch (DbUpdateConcurrencyException)
            {
                return new ResultatModificationRdv.VersionPerimee();
            }
            catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException && ErreursPostgres.EstCourseReservation(ex)
                && tentative < TentativesMax)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    /// <summary>
    /// Contrôles du créneau demandé, communs à la prise et à la reprogrammation (<c>controlerCreneauDemo</c>), dans cet
    /// ordre : 422 (<see cref="ReglesCreneau.Refus"/>), 409 créneau pris (avec une ligne « Conflit de créneau » au journal
    /// et les 3 prochains créneaux libres), 409 patient indisponible. <paramref name="saufId"/> : le RDV déplacé, qui ne
    /// s'occupe pas lui-même mais garde son créneau tant qu'il n'est pas déplacé (jamais proposé).
    /// </summary>
    private async Task<RefusCreneau?> ControlerCreneauAsync(Utilisateur auteur, Acteur acteur, Medecin medecin, Guid patientId,
        DateTimeOffset debut, Guid? saufId, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (ReglesCreneau.Refus(medecin, debut, maintenant) is { } raison) return new RefusCreneau.Invalide(raison);
        var fin = ReglesCreneau.Fin(medecin, debut);
        var occupants = await db.RendezVous.AsNoTracking()
            .Where(r => r.Statut != StatutRdv.Annule && r.Debut < fin && r.Fin > debut && (r.MedecinId == medecin.Id || r.PatientId == patientId))
            .ToListAsync(ct);

        if (ReglesCreneau.RdvSurCreneau(medecin.Id, debut, fin, occupants, saufId) is not null)
        {
            db.JournalAudit.Add(EntreeAudit.Par(auteur, maintenant, TypeAudit.Conflit, "Conflit de créneau", TypeEntite.RendezVous,
                saufId?.ToString(), FormatRdv.LibelleConflit(debut, medecin.Nom, medecin.Prenoms), acteur.AdresseIp));
            await db.SaveChangesAsync(ct);
            var limite = Minuit(ReglesCreneau.DernierJourReservable(JourClinique.Jour(maintenant)).AddDays(1));
            var depuis = Minuit(JourClinique.Jour(debut > maintenant ? debut : maintenant));
            var siens = await db.RendezVous.AsNoTracking()
                .Where(r => r.MedecinId == medecin.Id && r.Statut != StatutRdv.Annule && r.Fin > depuis && r.Debut < limite)
                .ToListAsync(ct);
            return new RefusCreneau.Pris(ReglesCreneau.ProchainsLibres(medecin, debut, siens, maintenant));
        }
        if (ReglesCreneau.RdvDuPatientSurCreneau(patientId, debut, fin, occupants, saufId) is not null)
            return new RefusCreneau.PatientIndisponible();
        return null;
    }

    /// <summary>
    /// Verrous d'une écriture qui occupe un créneau, jusqu'à la fin de la transaction, puis relecture de la fiche à jour :
    /// <list type="number">
    /// <item>verrou partagé sur la fiche du médecin (<c>FOR SHARE</c>) : une modification de la fiche (<c>FOR UPDATE</c>)
    ///   attend la fin de la prise, et inversement. Un verrou de ligne n'écrit pas la ligne : la version (<c>xmin</c>) de
    ///   la fiche ne change pas ;</item>
    /// <item>verrous consultatifs (<c>pg_advisory_xact_lock</c>) sur le médecin puis le patient, dans l'ordre de leurs
    ///   clés (jamais de cycle, donc jamais d'interblocage entre eux) : sans eux, deux insertions simultanées qui se
    ///   chevauchent attendent chacune la ligne non validée de l'autre pendant le contrôle de la contrainte d'exclusion,
    ///   et PostgreSQL abandonne l'une des deux (40P01), parfois en boucle quand elles sont nombreuses.</item>
    /// </list>
    /// </summary>
    private async Task<Medecin> VerrouillerAsync(Guid medecinId, Guid patientId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM medecins WHERE id = {medecinId} FOR SHARE", ct);
        await VerrouillerCreneauAsync(medecinId, patientId, ct);
        return await db.Medecins.AsNoTracking().SingleAsync(m => m.Id == medecinId, ct);
    }

    private async Task VerrouillerCreneauAsync(Guid medecinId, Guid patientId, CancellationToken ct)
    {
        foreach (var cle in new[] { CleVerrou(medecinId), CleVerrou(patientId) }.Distinct().Order())
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({cle})", ct);
    }

    /// <summary>Clé de verrou consultatif d'un identifiant (64 bits) : une collision ne ferait qu'attendre un peu plus.</summary>
    private static long CleVerrou(Guid id)
    {
        Span<byte> octets = stackalloc byte[16];
        id.TryWriteBytes(octets);
        return BitConverter.ToInt64(octets[..8]) ^ BitConverter.ToInt64(octets[8..]);
    }

    /* ------------------------------------------------------------------ */
    /* Arrivée, statut, annulation, restauration                           */
    /* ------------------------------------------------------------------ */

    /// <summary>POST (arrivée) ou DELETE (retrait) /rendez-vous/{id}/arrivee (§ 7). Secrétaire et Admin.</summary>
    public async Task<ResultatModificationRdv> ArriveeAsync(Acteur acteur, Guid id, string versionAttendue, bool arrivee, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var (lu, refus) = await ChargerPourModifierAsync(acteur, id, versionAttendue, ct);
        if (refus is not null) return refus;
        var rdv = lu!.Rdv;
        var maintenant = horloge.GetUtcNow();
        if (ReglesRdv.RefusArrivee(rdv, arrivee, JourClinique.Jour(maintenant)) is { } etat) return new ResultatModificationRdv.EtatIncompatible(etat);

        var avant = rdv.ArriveLe;
        if (arrivee) rdv.NoterArrivee(maintenant);
        else rdv.RetirerArrivee();
        var auteur = await AuteurAsync(acteur, ct);
        Journaliser(auteur, acteur, rdv, lu.Patient, maintenant, TypeAudit.Modification, arrivee ? "Arrivée du patient" : "Arrivée annulée",
            [Changement("arriveLe", "Arrivée", Heure(avant), Heure(rdv.ArriveLe))]);
        return await EnregistrerAsync(lu, null, ct);
    }

    /// <summary>POST /rendez-vous/{id}/statut (§ 8) : Honoré ou Absent, mémorisé pour la restauration.</summary>
    public async Task<ResultatModificationRdv> ChangerStatutAsync(Acteur acteur, Guid id, string versionAttendue, StatutRdv cible, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var (lu, refus) = await ChargerPourModifierAsync(acteur, id, versionAttendue, ct);
        if (refus is not null) return refus;
        var rdv = lu!.Rdv;
        var maintenant = horloge.GetUtcNow();
        if (ReglesRdv.RefusStatut(rdv, cible, maintenant) is { } etat) return new ResultatModificationRdv.EtatIncompatible(etat);

        var changement = ChangementStatutRdv.Avant(rdv, acteur.Id, maintenant);
        rdv.Terminer(cible);
        var auteur = await AuteurAsync(acteur, ct);
        Journaliser(auteur, acteur, rdv, lu.Patient, maintenant, TypeAudit.Modification, $"Statut → {FormatRdv.Statut(cible)}",
            [Changement("statut", "Statut", FormatRdv.Statut(changement.StatutAvant), FormatRdv.Statut(cible))]);
        return await EnregistrerAsync(lu, changement, ct);
    }

    /// <summary>POST /rendez-vous/{id}/annulation (§ 9) : motif obligatoire, mémorisée pour la restauration.</summary>
    public async Task<ResultatModificationRdv> AnnulerAsync(Acteur acteur, Guid id, string versionAttendue, DemandeAnnulation demande, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        ArgumentNullException.ThrowIfNull(demande);
        var (lu, refus) = await ChargerPourModifierAsync(acteur, id, versionAttendue, ct);
        if (refus is not null) return refus;
        var rdv = lu!.Rdv;
        var maintenant = horloge.GetUtcNow();
        if (ReglesRdv.RefusAnnulation(rdv, maintenant) is { } etat) return new ResultatModificationRdv.EtatIncompatible(etat);

        var changement = ChangementStatutRdv.Avant(rdv, acteur.Id, maintenant);
        rdv.Annuler(demande.Motif, demande.Commentaire, demande.PrevenirPatient);
        var auteur = await AuteurAsync(acteur, ct);
        Journaliser(auteur, acteur, rdv, lu.Patient, maintenant, TypeAudit.Annulation, "Annulation du RDV",
        [
            Changement("statut", "Statut", FormatRdv.Statut(changement.StatutAvant), FormatRdv.Statut(StatutRdv.Annule)),
            Changement("motifAnnulation", "Motif d’annulation", null, FormatRdv.Motif(demande.Motif)),
            Changement("commentaireAnnulation", "Commentaire", null, demande.Commentaire),
            Changement("prevenirPatient", "SMS au patient demandé", null, FormatRdv.OuiNon(demande.PrevenirPatient)),
        ]);
        return await EnregistrerAsync(lu, changement, ct);
    }

    /// <summary>
    /// POST /rendez-vous/{id}/restauration (§ 10) : remet l'état d'avant le dernier changement de statut, une seule fois,
    /// par son auteur, dans les 5 minutes. Le changement mémorisé est oublié.
    /// </summary>
    public async Task<ResultatModificationRdv> RestaurerAsync(Acteur acteur, Guid id, string versionAttendue, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var (lu, refus) = await ChargerPourModifierAsync(acteur, id, versionAttendue, ct);
        if (refus is not null) return refus;
        var rdv = lu!.Rdv;
        var maintenant = horloge.GetUtcNow();
        // Retirer une annulation réoccupe le créneau : mêmes verrous que la prise, avant de regarder s'il est repris.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (rdv.Statut == StatutRdv.Annule) await VerrouillerCreneauAsync(rdv.MedecinId, rdv.PatientId, ct);
        var changement = await db.ChangementsStatutRdv.SingleOrDefaultAsync(c => c.RendezVousId == id, ct);
        var creneauPris = rdv.Statut == StatutRdv.Annule && await db.RendezVous.AnyAsync(r =>
            r.Id != id && r.MedecinId == rdv.MedecinId && r.Debut == rdv.Debut && r.Statut != StatutRdv.Annule, ct);
        if (ReglesRdv.RefusRestauration(rdv, changement, acteur.Id, maintenant, creneauPris) is { } etat)
            return new ResultatModificationRdv.EtatIncompatible(etat);

        var statut = rdv.Statut;
        var motif = rdv.MotifAnnulation;
        var commentaire = rdv.CommentaireAnnulation;
        rdv.Restaurer(changement!);
        db.ChangementsStatutRdv.Remove(changement!);
        var changements = new List<ChangementChamp> { Changement("statut", "Statut", FormatRdv.Statut(statut), FormatRdv.Statut(rdv.Statut)) };
        if (statut == StatutRdv.Annule)
        {
            changements.Add(Changement("motifAnnulation", "Motif d’annulation", motif is { } m ? FormatRdv.Motif(m) : null,
                rdv.MotifAnnulation is { } apres ? FormatRdv.Motif(apres) : null));
            changements.Add(Changement("commentaireAnnulation", "Commentaire", commentaire, rdv.CommentaireAnnulation));
        }
        var auteur = await AuteurAsync(acteur, ct);
        Journaliser(auteur, acteur, rdv, lu.Patient, maintenant, TypeAudit.Modification, "Changement de statut annulé", changements);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return new ResultatModificationRdv.Modifie(lu);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ResultatModificationRdv.VersionPerimee();
        }
        catch (DbUpdateException ex) when (ErreursPostgres.ViolationExclusion(ex) is { } contrainte)
        {
            // Annulation retirée sur un créneau désormais occupé par chevauchement (et non au même instant) : la contrainte
            // d'exclusion refuse. Même réponse que la règle pour le médecin ; pour le patient, le 409 de la prise.
            db.ChangeTracker.Clear();
            return contrainte == ConfigurationRdv.ExclusionPatient
                ? new ResultatModificationRdv.CreneauRefuse(new RefusCreneau.PatientIndisponible())
                : new ResultatModificationRdv.EtatIncompatible(RaisonRefus.CreneauRepris);
        }
    }

    /// <summary>RDV suivi pour modification, après 404 → 403 périmètre → 409 version (If-Match passe avant les règles métier).</summary>
    private async Task<(RdvLu? Lu, ResultatModificationRdv? Refus)> ChargerPourModifierAsync(Acteur acteur, Guid id, string versionAttendue,
        CancellationToken ct)
    {
        var lu = await Lus(db.RendezVous.Where(r => r.Id == id)).SingleOrDefaultAsync(ct);
        if (lu is null) return (null, new ResultatModificationRdv.Introuvable());
        if (await HorsPerimetreAsync(acteur, lu.Rdv, ct)) return (null, new ResultatModificationRdv.AccesRefuse());
        if (lu.Rdv.VersionTexte != versionAttendue) return (null, new ResultatModificationRdv.VersionPerimee());
        return (lu, null);
    }

    /// <summary>
    /// Enregistre la modification et, pour un changement de statut, le mémorise avec la version obtenue — dans la même
    /// transaction : le <c>xmin</c> du RDV n'est connu qu'après son UPDATE (EF le relit par <c>RETURNING xmin</c>).
    /// </summary>
    private async Task<ResultatModificationRdv> EnregistrerAsync(RdvLu lu, ChangementStatutRdv? changement, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Modifié sur un autre poste entre la lecture et l'écriture : UPDATE … WHERE xmin = <lu> n'a touché aucune ligne.
            return new ResultatModificationRdv.VersionPerimee();
        }
        if (changement is not null)
        {
            changement.VersionApres = lu.Rdv.Version;
            await db.ChangementsStatutRdv.Where(c => c.RendezVousId == lu.Rdv.Id).ExecuteDeleteAsync(ct);
            db.ChangementsStatutRdv.Add(changement);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return new ResultatModificationRdv.Modifie(lu);
    }

    /* ------------------------------------------------------------------ */
    /* Outils                                                              */
    /* ------------------------------------------------------------------ */

    /// <summary>Périmètre de l'appelant : tous les RDV, ou ceux de sa fiche (déduite du compte, jamais d'un paramètre).</summary>
    private sealed record Perimetre(bool Refuse, Guid? MedecinId);

    private async Task<Perimetre> PerimetreAsync(Acteur acteur, CancellationToken ct)
    {
        if (acteur.Role != Role.Medecin) return new Perimetre(false, null);
        var fiche = await db.Utilisateurs.Where(u => u.Id == acteur.Id).Select(u => u.MedecinId).SingleOrDefaultAsync(ct);
        return fiche is null ? new Perimetre(true, null) : new Perimetre(false, fiche);
    }

    /// <summary>Un médecin sur le RDV d'un confrère (ou sans fiche) : 403 (<c>refusProprietaire</c>).</summary>
    private async Task<bool> HorsPerimetreAsync(Acteur acteur, Rdv rdv, CancellationToken ct)
    {
        var perimetre = await PerimetreAsync(acteur, ct);
        return perimetre.Refuse || (perimetre.MedecinId is { } moi && moi != rdv.MedecinId);
    }

    /// <summary>RDV avec le patient et le médecin joints (suivis par EF si la requête de départ l'est).</summary>
    private IQueryable<RdvLu> Lus(IQueryable<Rdv> rdvs) =>
        from r in rdvs
        join p in db.Patients on r.PatientId equals p.Id
        join m in db.Medecins on r.MedecinId equals m.Id
        select new RdvLu(r, new PatientResume(p.Id, p.Nom, p.Prenoms, p.Telephone, p.Sexe, p.DateNaissance),
            new MedecinResume(m.Id, m.Nom, m.Prenoms, m.Specialite));

    private Task<Utilisateur> AuteurAsync(Acteur acteur, CancellationToken ct) =>
        db.Utilisateurs.AsNoTracking().SingleAsync(u => u.Id == acteur.Id, ct);

    private void Journaliser(Utilisateur auteur, Acteur acteur, Rdv rdv, PatientResume patient, DateTimeOffset maintenant, TypeAudit type,
        string action, List<ChangementChamp> changements)
    {
        var entree = EntreeAudit.Par(auteur, maintenant, type, action, TypeEntite.RendezVous, rdv.Id.ToString(),
            FormatRdv.LibelleAudit(patient.Nom, patient.Prenoms, rdv.Debut), acteur.AdresseIp);
        entree.Changements = changements;
        db.JournalAudit.Add(entree);
    }

    private static ChangementChamp Changement(string champ, string libelle, string? avant, string? apres) =>
        new() { Champ = champ, Libelle = libelle, Avant = avant, Apres = apres };

    private static string? Heure(DateTimeOffset? instant) => instant is { } i ? FormatMedecin.HeureRdv(i) : null;

    private static MedecinResume Resume(Medecin m) => new(m.Id, m.Nom, m.Prenoms, m.Specialite);

    /// <summary>Minuit (heure d'Abidjan, donc UTC) d'un jour.</summary>
    private static DateTimeOffset Minuit(DateOnly jour) => new(jour.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
}
