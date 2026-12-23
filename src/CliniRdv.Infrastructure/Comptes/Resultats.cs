using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;

namespace CliniRdv.Infrastructure.Comptes;

/// <summary>Changement demandé par <c>PATCH /comptes/{id}</c> : un seul à la fois.</summary>
public abstract record ChangementCompte
{
    private ChangementCompte() { }

    /// <summary>Rôle et fiche rattachée (texte brut : un identifiant qui n'est pas un GUID désigne une fiche inexistante).</summary>
    public sealed record ChangerRole(Domaine.Comptes.Role NouveauRole, string? MedecinId) : ChangementCompte;

    public sealed record ChangerActif(bool NouvelEtat) : ChangementCompte;
}

public abstract record ResultatCreationCompte
{
    private ResultatCreationCompte() { }

    /// <summary>Compte créé ; le mot de passe temporaire n'est renvoyé qu'ici, une seule fois (jamais stocké en clair, jamais journalisé).</summary>
    public sealed record Cree(Utilisateur Compte, string MotDePasseTemporaire) : ResultatCreationCompte;

    public sealed record EmailPris : ResultatCreationCompte;

    public sealed record RattachementImpossible(string Message) : ResultatCreationCompte;
}

public abstract record ResultatModificationCompte
{
    private ResultatModificationCompte() { }

    /// <summary>Compte à jour (ou inchangé : rien n'est journalisé).</summary>
    public sealed record Enregistre(Utilisateur Compte) : ResultatModificationCompte;

    public sealed record Introuvable : ResultatModificationCompte;

    public sealed record VersionPerimee : ResultatModificationCompte;

    public sealed record Protege(RaisonProtection Raison) : ResultatModificationCompte;

    public sealed record RattachementImpossible(string Message) : ResultatModificationCompte;
}

public abstract record ResultatReinitialisation
{
    private ResultatReinitialisation() { }

    public sealed record Reinitialise(Utilisateur Compte, string MotDePasseTemporaire) : ResultatReinitialisation;

    public sealed record Introuvable : ResultatReinitialisation;

    public sealed record VersionPerimee : ResultatReinitialisation;

    public sealed record Protege(RaisonProtection Raison) : ResultatReinitialisation;
}
