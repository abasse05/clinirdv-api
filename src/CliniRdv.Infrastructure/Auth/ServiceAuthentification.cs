using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.Sessions;
using CliniRdv.Infrastructure.Persistance;
using CliniRdv.Infrastructure.Securite;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Auth;

/// <summary>
/// Cas d'usage de l'authentification (docs/api/regles-auth.md) : connexion, rafraîchissement, déconnexion,
/// changement de mot de passe, et vérification de session à chaque requête. Aucune notion HTTP ici : les endpoints
/// traduisent les résultats en réponses. Durée de vie « scoped » : partage le DbContext de la requête.
/// </summary>
public sealed class ServiceAuthentification(
    CliniRdvDbContext db,
    HacheurMotDePasse hacheur,
    EmetteurJetons emetteur,
    TimeProvider horloge)
{
    /* ------------------------------------------------------------------ */
    /* Connexion                                                          */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Ordre : blocage du couple (IP, e-mail) → vérification du mot de passe (toujours calculée) → refus générique
    /// compté et journalisé, ou session ouverte.
    /// </summary>
    public async Task<ResultatConnexion> ConnecterAsync(string emailSaisi, string motDePasse, string adresseIp, CancellationToken ct)
    {
        var email = Email.Normaliser(emailSaisi);
        var maintenant = horloge.GetUtcNow();

        var tentatives = await db.TentativesConnexion.FindAsync([adresseIp, email], ct);
        if (ReglesBlocage.AttenteRestante(tentatives, maintenant) is { } attente)
            return new ResultatConnexion.Bloquee(ReglesBlocage.SecondesRetryAfter(attente));

        var utilisateur = await db.Utilisateurs.SingleOrDefaultAsync(u => u.Email == email, ct);
        var verification = hacheur.Verifier(utilisateur, motDePasse);

        var motifRefus = (utilisateur, verification) switch
        {
            (null, _) => "Adresse inconnue",
            (_, VerificationMotDePasse.Echec) => "Mot de passe incorrect",
            ({ Actif: false }, _) => "Compte désactivé",
            _ when utilisateur.TemporaireExpire(maintenant) => "Mot de passe temporaire expiré",
            _ => null,
        };
        if (motifRefus is not null)
        {
            await EnregistrerEchecAsync(tentatives, adresseIp, email, utilisateur, "Connexion refusée", motifRefus, maintenant, ct);
            return new ResultatConnexion.Refusee();
        }

        var compte = utilisateur!;
        if (tentatives is not null) db.TentativesConnexion.Remove(tentatives);
        if (verification == VerificationMotDePasse.ValideARehacher) compte.EmpreinteMotDePasse = hacheur.Hacher(motDePasse);
        compte.DerniereConnexion = maintenant;

        var session = new SessionConnexion
        {
            UtilisateurId = compte.Id,
            Utilisateur = compte,
            OuverteLe = maintenant,
            ExpireLe = ReglesSession.FinSession(maintenant),
            Generation = compte.GenerationSession,
            AdresseIp = adresseIp,
        };
        db.Sessions.Add(session);
        var jetons = EmettreJetons(compte, session, maintenant);
        db.JournalAudit.Add(EntreeAudit.Par(compte, maintenant, TypeAudit.Connexion, "Connexion",
            TypeEntite.Session, session.Id.ToString(), "Session ouverte", adresseIp));

        await db.SaveChangesAsync(ct);
        return new ResultatConnexion.Ouverte(new SessionOuverte(compte, jetons));
    }

    /* ------------------------------------------------------------------ */
    /* Rafraîchissement et déconnexion                                    */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Rotation : le jeton présenté est consommé et remplacé. <c>null</c> = 401 (jeton inconnu, expiré, révoqué,
    /// session close, génération dépassée, compte désactivé). Un jeton déjà consommé, présenté après la marge de
    /// 30 s, révoque toute la session (vol présumé).
    /// </summary>
    public async Task<SessionOuverte?> RafraichirAsync(string? jetonBrut, CancellationToken ct)
    {
        if (JetonOpaque.EmpreinteSiBienForme(jetonBrut) is not { } empreinte) return null;

        var jeton = await db.JetonsRafraichissement
            .Include(j => j.Session).ThenInclude(s => s.Utilisateur)
            .SingleOrDefaultAsync(j => j.Empreinte == empreinte, ct);
        if (jeton is null) return null;

        var maintenant = horloge.GetUtcNow();
        var session = jeton.Session;
        var utilisateur = session.Utilisateur;

        if (jeton.UtiliseLe is { } utiliseLe)
        {
            if (maintenant - utiliseLe > ReglesSession.MargeReutilisation && session.RevoqueeLe is null)
            {
                session.RevoqueeLe = maintenant;
                db.JournalAudit.Add(EntreeAudit.Par(utilisateur, maintenant, TypeAudit.ConnexionRefusee, "Session révoquée",
                    TypeEntite.Session, session.Id.ToString(), "Jeton de rafraîchissement réutilisé", null));
                await db.SaveChangesAsync(ct);
            }
            return null;
        }

        var valide = jeton.RevoqueLe is null
            && session.RevoqueeLe is null
            && jeton.ExpireLe > maintenant
            && session.ExpireLe > maintenant
            && utilisateur.Actif
            && session.Generation == utilisateur.GenerationSession;
        if (!valide) return null;

        jeton.UtiliseLe = maintenant;
        var jetons = EmettreJetons(utilisateur, session, maintenant);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Un rafraîchissement concurrent a consommé ce jeton une fraction de seconde avant : refus simple.
            return null;
        }
        return new SessionOuverte(utilisateur, jetons);
    }

    /// <summary>Révoque la session du jeton présenté. Silencieux s'il est inconnu, expiré ou déjà révoqué (toujours 204).</summary>
    public async Task DeconnecterAsync(string? jetonBrut, CancellationToken ct)
    {
        if (JetonOpaque.EmpreinteSiBienForme(jetonBrut) is not { } empreinte) return;
        var session = await db.JetonsRafraichissement
            .Where(j => j.Empreinte == empreinte)
            .Select(j => j.Session)
            .SingleOrDefaultAsync(ct);
        if (session is null || session.RevoqueeLe is not null) return;
        session.RevoqueeLe = horloge.GetUtcNow();
        await db.SaveChangesAsync(ct);
    }

    /* ------------------------------------------------------------------ */
    /* Session courante                                                   */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Vérifiée à chaque requête authentifiée (une requête indexée) : session ouverte, non expirée, de la génération
    /// courante du compte, compte actif. <c>null</c> = 401. C'est ce qui rend la révocation immédiate.
    /// </summary>
    public Task<EtatSession?> LireEtatSessionAsync(Guid utilisateurId, Guid sessionId, int generation, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        return db.Sessions.AsNoTracking()
            .Where(s => s.Id == sessionId
                && s.UtilisateurId == utilisateurId
                && s.RevoqueeLe == null
                && s.ExpireLe > maintenant
                && s.Generation == generation
                && s.Utilisateur.Actif
                && s.Utilisateur.GenerationSession == generation)
            .Select(s => new EtatSession(s.Utilisateur.Role, s.Utilisateur.DoitChangerMotDePasse))
            .SingleOrDefaultAsync(ct);
    }

    public Task<Utilisateur?> LireCompteAsync(Guid utilisateurId, CancellationToken ct) =>
        db.Utilisateurs.AsNoTracking().SingleOrDefaultAsync(u => u.Id == utilisateurId && u.Actif, ct);

    /* ------------------------------------------------------------------ */
    /* Changement de mot de passe                                         */
    /* ------------------------------------------------------------------ */

    /// <summary>
    /// Suite de l'ordre des contrôles de regles-auth.md § 5, une fois la forme vérifiée par l'endpoint :
    /// 429 (blocage) → <c>actuel</c> absent ou faux (hors première connexion) → nouveau identique → changement.
    /// Le succès révoque les autres sessions (génération + 1) et renouvelle les jetons de la session courante.
    /// </summary>
    public async Task<ResultatChangementMotDePasse> ChangerMotDePasseAsync(
        Guid utilisateurId, Guid sessionId, string? actuel, string nouveau, string adresseIp, CancellationToken ct)
    {
        var maintenant = horloge.GetUtcNow();
        var session = await db.Sessions.Include(s => s.Utilisateur)
            .SingleOrDefaultAsync(s => s.Id == sessionId && s.UtilisateurId == utilisateurId, ct);
        if (session is null
            || session.RevoqueeLe is not null
            || session.ExpireLe <= maintenant
            || !session.Utilisateur.Actif
            || session.Generation != session.Utilisateur.GenerationSession)
            return new ResultatChangementMotDePasse.SessionInvalide();

        var utilisateur = session.Utilisateur;
        var tentatives = await db.TentativesConnexion.FindAsync([adresseIp, utilisateur.Email], ct);
        if (ReglesBlocage.AttenteRestante(tentatives, maintenant) is { } attente)
            return new ResultatChangementMotDePasse.Bloque(ReglesBlocage.SecondesRetryAfter(attente));

        // Première connexion : l'utilisateur vient de saisir le temporaire, `actuel` est ignoré.
        var temporaire = utilisateur.DoitChangerMotDePasse;
        if (!temporaire)
        {
            if (string.IsNullOrEmpty(actuel)) return new ResultatChangementMotDePasse.ActuelRequis();
            if (hacheur.Verifier(utilisateur, actuel) == VerificationMotDePasse.Echec)
            {
                await EnregistrerEchecAsync(tentatives, adresseIp, utilisateur.Email, utilisateur,
                    "Changement de mot de passe refusé", "Mot de passe actuel incorrect", maintenant, ct);
                return new ResultatChangementMotDePasse.ActuelIncorrect();
            }
        }
        if (hacheur.Verifier(utilisateur, nouveau) != VerificationMotDePasse.Echec)
            return new ResultatChangementMotDePasse.Identique(temporaire);

        utilisateur.EmpreinteMotDePasse = hacheur.Hacher(nouveau);
        utilisateur.DoitChangerMotDePasse = false;
        utilisateur.TemporaireExpireLe = null;
        utilisateur.RevoquerSessions();
        // La session courante survit : elle passe à la nouvelle génération, et ses jetons sont remplacés.
        session.Generation = utilisateur.GenerationSession;
        var anciens = await db.JetonsRafraichissement
            .Where(j => j.SessionId == session.Id && j.UtiliseLe == null && j.RevoqueLe == null)
            .ToListAsync(ct);
        foreach (var ancien in anciens) ancien.RevoqueLe = maintenant;
        if (tentatives is not null) db.TentativesConnexion.Remove(tentatives);

        var jetons = EmettreJetons(utilisateur, session, maintenant);
        db.JournalAudit.Add(EntreeAudit.Par(utilisateur, maintenant, TypeAudit.Compte, "Mot de passe changé par l’utilisateur",
            TypeEntite.Utilisateur, utilisateur.Id.ToString(), utilisateur.Email, adresseIp));

        await db.SaveChangesAsync(ct);
        return new ResultatChangementMotDePasse.Change(new SessionOuverte(utilisateur, jetons));
    }

    /* ------------------------------------------------------------------ */
    /* Outils                                                             */
    /* ------------------------------------------------------------------ */

    private Jetons EmettreJetons(Utilisateur utilisateur, SessionConnexion session, DateTimeOffset maintenant)
    {
        var (brut, empreinte) = JetonOpaque.Generer();
        var jeton = new JetonRafraichissement
        {
            SessionId = session.Id,
            Empreinte = empreinte,
            CreeLe = maintenant,
            ExpireLe = ReglesSession.FinRafraichissement(maintenant, session.ExpireLe),
        };
        db.JetonsRafraichissement.Add(jeton);
        var (acces, accesExpireLe) = emetteur.Creer(utilisateur, session, maintenant);
        return new Jetons(acces, accesExpireLe, brut, jeton.ExpireLe);
    }

    /// <summary>
    /// Compte un échec pour le couple (IP, e-mail), que le compte existe ou non, et le journalise (avec le blocage
    /// s'il se déclenche). Le journal, réservé à l'Admin, garde le vrai motif ; la réponse reste générique.
    /// </summary>
    private async Task EnregistrerEchecAsync(TentativesConnexion? tentatives, string adresseIp, string email,
        Utilisateur? utilisateur, string action, string motif, DateTimeOffset maintenant, CancellationToken ct)
    {
        if (tentatives is null)
        {
            tentatives = new TentativesConnexion { AdresseIp = adresseIp, Email = email };
            db.TentativesConnexion.Add(tentatives);
        }
        var (rang, bloque) = ReglesBlocage.EnregistrerEchec(tentatives, maintenant);
        db.JournalAudit.Add(Refus(utilisateur, email, maintenant, action, $"{motif} · {Libelles.OrdinalFeminin(rang)} tentative", adresseIp));
        if (!bloque)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        // Deux entrées au même instant : EF Core ordonne les insertions d'un même SaveChanges par clé, pas par ordre
        // d'ajout. Deux enregistrements successifs, dans une transaction, garantissent que le numéro du blocage suit
        // celui de la tentative, et que les deux sont écrits ou aucun.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        db.JournalAudit.Add(Refus(utilisateur, email, maintenant, "Connexion bloquée",
            $"{ReglesBlocage.EchecsMax} échecs · bloquée {ReglesBlocage.DureeBlocage.TotalMinutes:0} min depuis cette adresse", adresseIp));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    private static EntreeAudit Refus(Utilisateur? utilisateur, string email, DateTimeOffset maintenant, string action, string libelle, string adresseIp) =>
        utilisateur is null
            ? EntreeAudit.Anonyme(email, maintenant, TypeAudit.ConnexionRefusee, action, TypeEntite.Session, libelle, adresseIp)
            : EntreeAudit.Par(utilisateur, maintenant, TypeAudit.ConnexionRefusee, action, TypeEntite.Session, null, libelle, adresseIp);
}
