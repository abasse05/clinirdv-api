using System.Globalization;
using System.Security.Cryptography;
using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;
using CliniRdv.Infrastructure.Persistance;
using CliniRdv.Infrastructure.Securite;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Comptes;

/// <summary>
/// Gestion des comptes par l'Admin (docs/api/regles-comptes.md) : liste, création avec mot de passe temporaire,
/// changement de rôle ou de fiche, désactivation et réactivation, réinitialisation du mot de passe. Les comptes ne
/// sont jamais supprimés. Jamais de mot de passe ni d'empreinte dans le journal. Durée de vie « scoped ».
/// </summary>
public sealed class ServiceComptes(CliniRdvDbContext db, HacheurMotDePasse hacheur, TimeProvider horloge)
{
    /// <summary>
    /// Clé du verrou consultatif PostgreSQL (<c>pg_advisory_xact_lock</c>) qui sérialise les modifications de comptes :
    /// deux Admins qui se retirent mutuellement le rôle au même instant ne peuvent pas laisser la clinique sans Admin.
    /// </summary>
    private const long VerrouComptes = 0x436C_6952_6476_0001; // « CliRdv » + 1

    public async Task<IReadOnlyList<Utilisateur>> ListerAsync(CancellationToken ct)
    {
        var comptes = await db.Utilisateurs.AsNoTracking().ToListAsync(ct);
        comptes.Sort(ReglesComptes.Comparer);
        return comptes;
    }

    public Task<Utilisateur?> LireAsync(Guid id, CancellationToken ct) =>
        db.Utilisateurs.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id, ct);

    /// <summary>Ordre : 409 e-mail pris (sans casse, désactivés compris) → 409 rattachement → 201.</summary>
    public async Task<ResultatCreationCompte> CreerAsync(Acteur acteur, DonneesCompte donnees, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        ArgumentNullException.ThrowIfNull(donnees);
        // L'e-mail est stocké normalisé (minuscules) : l'égalité simple suffit à ignorer la casse.
        if (await db.Utilisateurs.AnyAsync(u => u.Email == donnees.Email, ct)) return new ResultatCreationCompte.EmailPris();

        var fiche = await LireFicheAsync(donnees.MedecinId, ct);
        if (ReglesComptes.RefusRattachement(donnees.Role, donnees.MedecinId, fiche) is { } refus)
            return new ResultatCreationCompte.RattachementImpossible(refus);

        var maintenant = horloge.GetUtcNow();
        var motDePasse = MotDePasseTemporaire.Generer(RandomNumberGenerator.GetInt32);
        var compte = new Utilisateur
        {
            NomComplet = donnees.NomComplet,
            Email = donnees.Email,
            Role = donnees.Role,
            MedecinId = donnees.Role == Role.Medecin ? fiche?.Id : null,
            EmpreinteMotDePasse = hacheur.Hacher(motDePasse),
            DoitChangerMotDePasse = true,
            TemporaireExpireLe = maintenant + MotDePasseTemporaire.Validite,
            CreeLe = maintenant,
        };
        db.Utilisateurs.Add(compte);

        List<ChangementChamp> changements =
        [
            Changement("nomComplet", "Nom", null, compte.NomComplet),
            Changement("email", "E-mail", null, compte.Email),
            Changement("role", "Rôle", null, ReglesComptes.RoleCourt(compte.Role)),
        ];
        if (compte.MedecinId is { } medecinId) changements.Add(Changement("medecinId", "Fiche médecin", null, await NomFicheAsync(medecinId, ct)));
        await JournaliserAsync(acteur, compte, maintenant, "Compte créé · mot de passe temporaire", changements, ct);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e) when (ErreursPostgres.EstViolationUnicite(e, ErreursPostgres.IndexEmailUtilisateur))
        {
            return new ResultatCreationCompte.EmailPris();
        }
        catch (DbUpdateException e) when (ErreursPostgres.EstViolationUnicite(e, ErreursPostgres.IndexMedecinUtilisateur))
        {
            return new ResultatCreationCompte.RattachementImpossible("Cette fiche médecin est déjà rattachée à un autre compte.");
        }
        return new ResultatCreationCompte.Cree(compte, motDePasse);
    }

    /// <summary>
    /// Suite de l'ordre des contrôles (regles-comptes.md § 6), après 401/403/400 : 404 → 409 version → 409 protection →
    /// 409 rattachement → inchangé (200 sans journal) → modification. Désactivation et changement de rôle révoquent
    /// les sessions du compte ; un compte qui quitte le rôle Médecin est détaché de sa fiche.
    /// </summary>
    public async Task<ResultatModificationCompte> ModifierAsync(Acteur acteur, Guid id, string versionAttendue, ChangementCompte changement,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        ArgumentNullException.ThrowIfNull(changement);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({VerrouComptes})", ct);

        var compte = await db.Utilisateurs.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (compte is null) return new ResultatModificationCompte.Introuvable();
        if (compte.Version.ToString(CultureInfo.InvariantCulture) != versionAttendue) return new ResultatModificationCompte.VersionPerimee();

        ActionCompte action = changement switch
        {
            ChangementCompte.ChangerActif a => new ActionCompte.ChangerActif(a.NouvelEtat),
            ChangementCompte.ChangerRole r => new ActionCompte.ChangerRole(r.NouveauRole),
            _ => throw new ArgumentOutOfRangeException(nameof(changement)),
        };
        var autresAdminsActifs = await db.Utilisateurs.CountAsync(u => u.Id != compte.Id && u.Role == Role.Admin && u.Actif, ct);
        var cible = new CompteProtege(compte.Id, compte.Role, compte.Actif);
        if (ReglesComptes.RefusProtection(acteur.Id, cible, action, autresAdminsActifs) is { } raison)
            return new ResultatModificationCompte.Protege(raison);

        var maintenant = horloge.GetUtcNow();
        string libelle;
        var changements = new List<ChangementChamp>();
        switch (changement)
        {
            case ChangementCompte.ChangerActif a:
                if (a.NouvelEtat == compte.Actif) return new ResultatModificationCompte.Enregistre(compte);
                libelle = a.NouvelEtat ? "Compte réactivé" : "Compte désactivé";
                changements.Add(Changement("actif", "Statut", compte.Actif ? "Actif" : "Désactivé", a.NouvelEtat ? "Actif" : "Désactivé"));
                compte.Actif = a.NouvelEtat;
                compte.DesactiveLe = a.NouvelEtat ? null : maintenant;
                // Réactivation : le mot de passe en place redevient valable, les sessions closes le restent.
                if (!a.NouvelEtat) compte.RevoquerSessions();
                break;

            case ChangementCompte.ChangerRole r:
                var fiche = await LireFicheAsync(r.MedecinId, ct);
                if (ReglesComptes.RefusRattachement(r.NouveauRole, r.MedecinId, fiche, compte.Id) is { } refus)
                    return new ResultatModificationCompte.RattachementImpossible(refus);
                var medecinId = r.NouveauRole == Role.Medecin ? fiche?.Id : null;
                if (r.NouveauRole == compte.Role && medecinId == compte.MedecinId) return new ResultatModificationCompte.Enregistre(compte);

                libelle = r.NouveauRole == compte.Role ? "Fiche médecin rattachée" : "Rôle modifié";
                if (r.NouveauRole != compte.Role)
                    changements.Add(Changement("role", "Rôle", ReglesComptes.RoleCourt(compte.Role), ReglesComptes.RoleCourt(r.NouveauRole)));
                if (medecinId != compte.MedecinId)
                {
                    changements.Add(Changement("medecinId", "Fiche médecin",
                        compte.MedecinId is { } ancien ? await NomFicheAsync(ancien, ct) : null,
                        medecinId is { } nouveau ? await NomFicheAsync(nouveau, ct) : null));
                }
                // Le changement de rôle révoque les sessions : le compte reçoit ses nouveaux droits à la reconnexion.
                if (r.NouveauRole != compte.Role) compte.RevoquerSessions();
                compte.Role = r.NouveauRole;
                compte.MedecinId = medecinId;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(changement));
        }

        await JournaliserAsync(acteur, compte, maintenant, libelle, changements, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ResultatModificationCompte.VersionPerimee();
        }
        catch (DbUpdateException e) when (ErreursPostgres.EstViolationUnicite(e, ErreursPostgres.IndexMedecinUtilisateur))
        {
            return new ResultatModificationCompte.RattachementImpossible("Cette fiche médecin est déjà rattachée à un autre compte.");
        }
        return new ResultatModificationCompte.Enregistre(compte);
    }

    /// <summary>
    /// Nouveau mot de passe temporaire (24 h, à changer à la connexion), renvoyé une seule fois. Révoque toutes les
    /// sessions du compte. Ordre : 404 → 409 version → 409 <c>soi-meme-reinitialisation</c>.
    /// </summary>
    public async Task<ResultatReinitialisation> ReinitialiserAsync(Acteur acteur, Guid id, string versionAttendue, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(acteur);
        var compte = await db.Utilisateurs.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (compte is null) return new ResultatReinitialisation.Introuvable();
        if (compte.Version.ToString(CultureInfo.InvariantCulture) != versionAttendue) return new ResultatReinitialisation.VersionPerimee();
        var cible = new CompteProtege(compte.Id, compte.Role, compte.Actif);
        if (ReglesComptes.RefusProtection(acteur.Id, cible, new ActionCompte.Reinitialiser(), autresAdminsActifs: 0) is { } raison)
            return new ResultatReinitialisation.Protege(raison);

        var maintenant = horloge.GetUtcNow();
        var motDePasse = MotDePasseTemporaire.Generer(RandomNumberGenerator.GetInt32);
        compte.EmpreinteMotDePasse = hacheur.Hacher(motDePasse);
        compte.DoitChangerMotDePasse = true;
        compte.TemporaireExpireLe = maintenant + MotDePasseTemporaire.Validite;
        compte.RevoquerSessions();
        await JournaliserAsync(acteur, compte, maintenant, "Mot de passe réinitialisé · sessions révoquées", [], ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new ResultatReinitialisation.VersionPerimee();
        }
        return new ResultatReinitialisation.Reinitialise(compte, motDePasse);
    }

    /* ------------------------------------------------------------------ */

    /// <summary>Fiche visée par un rattachement et le compte qui la tient ; <c>null</c> si l'identifiant n'est pas un GUID ou n'existe pas.</summary>
    private async Task<FicheRattachement?> LireFicheAsync(string? medecinId, CancellationToken ct)
    {
        if (!Guid.TryParse(medecinId, out var id)) return null;
        return await db.Medecins.AsNoTracking()
            .Where(m => m.Id == id)
            .Select(m => new FicheRattachement(m.Id, db.Utilisateurs.Where(u => u.MedecinId == m.Id).Select(u => (Guid?)u.Id).FirstOrDefault()))
            .SingleOrDefaultAsync(ct);
    }

    private async Task<string?> NomFicheAsync(Guid medecinId, CancellationToken ct)
    {
        var fiche = await db.Medecins.AsNoTracking().Where(m => m.Id == medecinId).Select(m => new { m.Nom, m.Prenoms }).SingleOrDefaultAsync(ct);
        return fiche is null ? null : FormatMedecin.NomMedecin(fiche.Nom, fiche.Prenoms);
    }

    private static ChangementChamp Changement(string champ, string libelle, string? avant, string? apres) =>
        new() { Champ = champ, Libelle = libelle, Avant = avant, Apres = apres };

    /// <summary>Entrée « Compte » sur l'entité Utilisateur, libellée par l'e-mail. Jamais de mot de passe, même temporaire.</summary>
    private async Task JournaliserAsync(Acteur acteur, Utilisateur compte, DateTimeOffset maintenant, string action,
        List<ChangementChamp> changements, CancellationToken ct)
    {
        var auteur = acteur.Id == compte.Id ? compte : await db.Utilisateurs.AsNoTracking().SingleAsync(u => u.Id == acteur.Id, ct);
        var entree = EntreeAudit.Par(auteur, maintenant, TypeAudit.Compte, action, TypeEntite.Utilisateur, compte.Id.ToString(),
            compte.Email, acteur.AdresseIp);
        entree.Changements = changements;
        db.JournalAudit.Add(entree);
    }
}
