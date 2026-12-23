using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Règles des comptes : mêmes messages et priorités que lib/comptes.ts.</summary>
public class ReglesComptesTests
{
    private static readonly Guid Moi = Guid.CreateVersion7();
    private static readonly Guid Autre = Guid.CreateVersion7();

    private static Dictionary<string, string> Erreurs(SaisieCompte s) => ReglesComptes.Valider(s).Erreurs.ToDictionary(e => e.Champ, e => e.Message);

    [Fact]
    public void Creation_valide_email_normalise()
    {
        var r = ReglesComptes.Valider(new SaisieCompte("  Dr  Koné Mariam ", " M.Kone@LesPalmiers.ci ", "Medecin", "m-1"));
        Assert.Equal(new DonneesCompte("Dr Koné Mariam", "m.kone@lespalmiers.ci", Role.Medecin, "m-1"), r.Donnees);
    }

    [Fact]
    public void Messages_par_champ()
    {
        var e = Erreurs(new SaisieCompte(null, null, "medecin", null));
        Assert.Equal("Le nom et les prénoms sont obligatoires.", e["nomComplet"]);
        Assert.Equal("L’adresse e-mail est obligatoire.", e["email"]);
        Assert.Equal("Choisissez un rôle.", e["role"]); // casse comprise
        Assert.False(e.ContainsKey("medecinId"));     // rôle invalide : pas de contrôle de fiche
        Assert.Equal("120 caractères au plus.", Erreurs(new SaisieCompte(new string('a', 121), "a@b.ci", "Admin", null))["nomComplet"]);
        Assert.True(ReglesComptes.Valider(new SaisieCompte(new string('a', 120), "a@b.ci", "Admin", null)).Ok);
        Assert.Equal("Lettres, espaces, apostrophes et traits d’union uniquement.", Erreurs(new SaisieCompte("Yapi 2", "a@b.ci", "Admin", null))["nomComplet"]);
        Assert.Equal("Adresse e-mail invalide, par exemple prenom.nom@lespalmiers.ci.", Erreurs(new SaisieCompte("Yapi", "a@b", "Admin", null))["email"]);
    }

    [Fact]
    public void Fiche_obligatoire_pour_un_medecin_interdite_sinon()
    {
        Assert.Equal("Choisissez la fiche médecin à rattacher.", Erreurs(new SaisieCompte("Yao", "a@b.ci", "Medecin", ""))["medecinId"]);
        Assert.Equal("Seul un compte Médecin se rattache à une fiche médecin.", Erreurs(new SaisieCompte("Yao", "a@b.ci", "Admin", "m-1"))["medecinId"]);
        Assert.Equal("Fiche médecin invalide.", Erreurs(new SaisieCompte("Yao", "a@b.ci", "Admin", null, MedecinIdMalType: true))["medecinId"]);
    }

    [Fact]
    public void Rattachement()
    {
        var libre = new FicheRattachement(Guid.CreateVersion7(), null);
        var prise = new FicheRattachement(Guid.CreateVersion7(), Autre);
        Assert.Null(ReglesComptes.RefusRattachement(Role.Medecin, "x", libre));
        Assert.Equal("Cette fiche médecin n’existe pas.", ReglesComptes.RefusRattachement(Role.Medecin, "x", null));
        Assert.Equal("Cette fiche médecin est déjà rattachée à un autre compte.", ReglesComptes.RefusRattachement(Role.Medecin, "x", prise, Moi));
        Assert.Null(ReglesComptes.RefusRattachement(Role.Medecin, "x", prise, Autre)); // déjà la sienne
        Assert.Equal("Choisissez la fiche médecin à rattacher.", ReglesComptes.RefusRattachement(Role.Medecin, null, null));
        Assert.Null(ReglesComptes.RefusRattachement(Role.Secretaire, null, null));
        Assert.Equal("Seul un compte Médecin se rattache à une fiche médecin.", ReglesComptes.RefusRattachement(Role.Secretaire, "x", libre));
    }

    private static string? Refus(CompteProtege cible, ActionCompte action, int autresAdmins = 1) =>
        ReglesComptes.RefusProtection(Moi, cible, action, autresAdmins)?.Code;

    [Fact]
    public void Soi_meme_passe_avant_dernier_admin()
    {
        var moi = new CompteProtege(Moi, Role.Admin, true);
        Assert.Equal("soi-meme-desactivation", Refus(moi, new ActionCompte.ChangerActif(false), autresAdmins: 0));
        Assert.Equal("soi-meme-role", Refus(moi, new ActionCompte.ChangerRole(Role.Secretaire), autresAdmins: 0));
        Assert.Equal("soi-meme-reinitialisation", Refus(moi, new ActionCompte.Reinitialiser()));
    }

    [Fact]
    public void Dernier_admin_actif()
    {
        var admin = new CompteProtege(Autre, Role.Admin, true);
        Assert.Equal("dernier-admin", Refus(admin, new ActionCompte.ChangerActif(false), autresAdmins: 0));
        Assert.Equal("dernier-admin", Refus(admin, new ActionCompte.ChangerRole(Role.Medecin), autresAdmins: 0));
        Assert.Null(Refus(admin, new ActionCompte.ChangerActif(false), autresAdmins: 1));
        Assert.Equal("Il doit toujours rester au moins un compte Admin actif.", RaisonProtection.DernierAdmin.Message);
    }

    [Fact]
    public void Jamais_refuse_reactivation_passage_admin_reinitialisation_d_un_autre_ou_compte_non_admin()
    {
        Assert.Null(Refus(new CompteProtege(Moi, Role.Admin, false), new ActionCompte.ChangerActif(true), 0));
        Assert.Null(Refus(new CompteProtege(Moi, Role.Admin, true), new ActionCompte.ChangerRole(Role.Admin), 0));
        Assert.Null(Refus(new CompteProtege(Autre, Role.Admin, true), new ActionCompte.Reinitialiser(), 0));
        Assert.Null(Refus(new CompteProtege(Autre, Role.Secretaire, true), new ActionCompte.ChangerActif(false), 0));
        // Un Admin déjà désactivé n'est pas « retiré » : on peut changer son rôle même sans autre Admin.
        Assert.Null(Refus(new CompteProtege(Autre, Role.Admin, false), new ActionCompte.ChangerRole(Role.Secretaire), 0));
    }

    [Fact]
    public void Tri_actifs_puis_role_puis_nom_sans_dr()
    {
        static Utilisateur U(string nom, Role role, bool actif = true) => new() { NomComplet = nom, Email = nom, Role = role, Actif = actif, EmpreinteMotDePasse = "-" };
        var liste = new List<Utilisateur>
        {
            U("Assi Prisca", Role.Secretaire, actif: false), U("Dr Yao Kouadio", Role.Medecin), U("Dr Bamba Fatou", Role.Medecin),
            U("Yapi Adjoua", Role.Secretaire), U("Kouadio Serge", Role.Admin), U("Dr Ehui Clarisse", Role.Medecin, actif: false),
        };
        liste.Sort(ReglesComptes.Comparer);
        Assert.Equal(["Kouadio Serge", "Yapi Adjoua", "Dr Bamba Fatou", "Dr Yao Kouadio", "Assi Prisca", "Dr Ehui Clarisse"], liste.Select(u => u.NomComplet));
    }

    [Fact]
    public void Noms_normalises_pour_le_tri()
    {
        Assert.Equal("nguessan paul", Noms.NormaliserNom("N’Guessan  Paul"));
        Assert.Equal("jean marc", Noms.NormaliserNom("Jean-Marc"));
        Assert.Equal("marietou", Noms.NormaliserNom("Mariétou"));
    }
}
