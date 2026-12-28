using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Dossiers patients : mêmes règles, messages et ordre que lib/patients.ts et lib/phone.ts.</summary>
public class ReglesPatientsTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 7);

    private static Dictionary<string, ValeurSaisie> Saisie(
        string? nom = "Kouassi", string? prenoms = "Aya", string? sexe = "Femme", string? date = "1981-03-14",
        string? telephone = "07 08 12 34 56", string? adresse = null)
    {
        var s = new Dictionary<string, ValeurSaisie>();
        void Mettre(string champ, string? v) { if (v is not null) s[champ] = ValeurSaisie.Chaine(v); }
        Mettre("nom", nom);
        Mettre("prenoms", prenoms);
        Mettre("sexe", sexe);
        Mettre("dateNaissance", date);
        Mettre("telephone", telephone);
        Mettre("adresse", adresse);
        return s;
    }

    private static Dictionary<string, string> Erreurs(Dictionary<string, ValeurSaisie> s) =>
        ReglesPatients.Valider(s, Aujourdhui).Erreurs.ToDictionary(e => e.Champ, e => e.Message);

    private static DonneesPatient Dossier(string nom = "Kouassi", string prenoms = "Aya", string date = "1981-03-14", string tel = "+2250708123456") =>
        new(nom, prenoms, Sexe.Femme, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), tel, null);

    private static PatientExistant Existant(int numero, string nom = "Kouassi", string prenoms = "Aya", string date = "1981-03-14", string tel = "+2250505050505") =>
        new(Guid.CreateVersion7(), numero, nom, prenoms, Sexe.Femme, DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), tel);

    /* ------------------------------------------------------------------ */
    /* Téléphone                                                           */
    /* ------------------------------------------------------------------ */

    [Theory]
    [InlineData("0708123456", "+2250708123456")]
    [InlineData("07 08 12 34 56", "+2250708123456")]
    [InlineData("+225 07 08 12 34 56", "+2250708123456")]
    [InlineData("2250708123456", "+2250708123456")]
    [InlineData("27.22.44.51.70", "+2252722445170")]
    public void Telephone_accepte_en_local_ou_en_E164(string saisi, string e164)
    {
        Assert.Null(Telephones.Erreur(saisi));
        Assert.Equal(e164, Telephones.VersE164(saisi));
    }

    [Theory]
    [InlineData("", "Le numéro de téléphone est obligatoire.")]
    [InlineData("07 08 12 34 5", "Le numéro doit avoir 10 chiffres, par exemple 07\u00a008\u00a012\u00a034\u00a056.")]
    [InlineData("07 08 12 34 567", "Le numéro doit comporter 10 chiffres.")]
    [InlineData("+225 07 08 12 34 567", "Le numéro doit comporter 10 chiffres.")]
    [InlineData("0908123456", "Le numéro doit commencer par 01, 05, 07, 21, 25 ou 27.")]
    public void Telephone_refuse_jamais_tronque(string saisi, string message) => Assert.Equal(message, Telephones.Erreur(saisi));

    [Fact]
    public void Telephone_affiche_par_paires() => Assert.Equal("+225 07 08 12 34 56", Telephones.Affiche("+2250708123456"));

    /* ------------------------------------------------------------------ */
    /* Validation                                                          */
    /* ------------------------------------------------------------------ */

    [Fact]
    public void Dossier_valide_normalise()
    {
        var (d, erreurs) = ReglesPatients.Valider(Saisie(nom: "  Kouassi ", prenoms: "Affoué   Grâce", adresse: "  Cocody   Angré "), Aujourdhui);
        Assert.Empty(erreurs);
        Assert.Equal(new DonneesPatient("Kouassi", "Affoué Grâce", Sexe.Femme, new DateOnly(1981, 3, 14), "+2250708123456", "Cocody Angré"), d);
    }

    [Fact]
    public void Corps_vide_une_erreur_par_champ_obligatoire_dans_l_ordre_du_formulaire()
    {
        var erreurs = ReglesPatients.Valider(new Dictionary<string, ValeurSaisie>(), Aujourdhui).Erreurs;
        Assert.Equal(["nom", "prenoms", "sexe", "dateNaissance", "telephone"], erreurs.Select(e => e.Champ));
        Assert.Equal(["Le nom est obligatoire.", "Les prénoms sont obligatoires.", "Choisissez Femme ou Homme.",
            "La date de naissance est obligatoire.", "Le numéro de téléphone est obligatoire."], erreurs.Select(e => e.Message));
    }

    [Fact]
    public void Longueurs_maximales_exactes()
    {
        Assert.Empty(Erreurs(Saisie(nom: new string('a', 80), prenoms: new string('b', 120), adresse: new string('c', 200))));
        Assert.Equal("80 caractères au plus.", Erreurs(Saisie(nom: new string('a', 81)))["nom"]);
        Assert.Equal("120 caractères au plus.", Erreurs(Saisie(prenoms: new string('b', 121)))["prenoms"]);
        Assert.Equal("200 caractères au plus.", Erreurs(Saisie(adresse: new string('c', 201)))["adresse"]);
    }

    [Theory]
    [InlineData("N’Guessan")]
    [InlineData("Jean-Marc")]
    [InlineData("St. Clair")]
    [InlineData("D'Almeida")]
    public void Noms_admis(string nom) => Assert.Empty(Erreurs(Saisie(nom: nom)));

    [Theory]
    [InlineData("Kouassi2")]
    [InlineData("-Kouassi")]
    [InlineData("Kouassi/Aya")]
    public void Noms_refuses(string nom) =>
        Assert.Equal("Lettres, espaces, apostrophes et traits d’union uniquement.", Erreurs(Saisie(nom: nom))["nom"]);

    [Theory]
    [InlineData("femme")]
    [InlineData("0")]
    [InlineData("F")]
    public void Sexe_exactement_Femme_ou_Homme(string sexe) => Assert.Equal("Choisissez Femme ou Homme.", Erreurs(Saisie(sexe: sexe))["sexe"]);

    [Fact]
    public void Champ_mal_type_meme_message_que_absent()
    {
        var s = Saisie();
        s["nom"] = ValeurSaisie.Autre;
        s["telephone"] = ValeurSaisie.Autre;
        s["adresse"] = ValeurSaisie.Autre;
        var e = Erreurs(s);
        Assert.Equal("Le nom est obligatoire.", e["nom"]);
        Assert.Equal("Le numéro de téléphone est obligatoire.", e["telephone"]);
        Assert.Equal("Adresse invalide.", e["adresse"]);
    }

    [Fact]
    public void Adresse_vide_ou_nulle_devient_null()
    {
        Assert.Null(ReglesPatients.Valider(Saisie(adresse: "   "), Aujourdhui).Donnees!.Adresse);
        var s = Saisie();
        s["adresse"] = ValeurSaisie.Nulle;
        Assert.Null(ReglesPatients.Valider(s, Aujourdhui).Donnees!.Adresse);
    }

    [Theory]
    [InlineData("2026-12-07", null)]                                    // aujourd'hui accepté
    [InlineData("2026-12-08", "La date de naissance ne peut pas être dans le futur.")]
    [InlineData("1905-12-08", null)]                                    // 120 ans révolus (121 demain)
    [InlineData("1905-12-07", "Vérifiez l’année : plus de 120 ans.")]   // 121 ans aujourd'hui
    [InlineData("1990-02-31", "Date invalide : utilisez le format jj/mm/aaaa, par exemple 14/03/1981.")]
    [InlineData("14/03/1981", "Date invalide : utilisez le format jj/mm/aaaa, par exemple 14/03/1981.")]
    [InlineData("", "La date de naissance est obligatoire.")]
    public void Date_de_naissance_bornes(string date, string? message) =>
        Assert.Equal(message, ReglesPatients.ErreurDateNaissance(date, Aujourdhui, out _));

    [Fact]
    public void Age_en_annees_revolues()
    {
        Assert.Equal(120, ReglesPatients.Age(new DateOnly(1906, 12, 7), Aujourdhui));
        Assert.Equal(119, ReglesPatients.Age(new DateOnly(1906, 12, 8), Aujourdhui));
        Assert.Equal(121, ReglesPatients.Age(new DateOnly(1905, 12, 7), Aujourdhui));
        Assert.Equal(120, ReglesPatients.Age(new DateOnly(1905, 12, 8), Aujourdhui));
    }

    [Fact]
    public void Modification_seulement_les_champs_presents_meme_nuls()
    {
        var (m, erreurs) = ReglesPatients.ValiderModification(Saisie(nom: null, prenoms: null, sexe: null, date: null, telephone: "0505050505"), Aujourdhui);
        Assert.Empty(erreurs);
        Assert.Equal(new ModificationPatient(Telephone: "+2250505050505"), m);

        var s = new Dictionary<string, ValeurSaisie> { ["nom"] = ValeurSaisie.Nulle };
        Assert.Equal("Le nom est obligatoire.", Assert.Single(ReglesPatients.ValiderModification(s, Aujourdhui).Erreurs).Message);

        var adresse = new Dictionary<string, ValeurSaisie> { ["adresse"] = ValeurSaisie.Nulle };
        var effacee = ReglesPatients.ValiderModification(adresse, Aujourdhui).Modification!;
        Assert.False(effacee.EstVide);
        Assert.Null(effacee.AppliquerA(Dossier() with { Adresse = "Cocody" }).Adresse);

        Assert.True(ReglesPatients.ValiderModification(new Dictionary<string, ValeurSaisie>(), Aujourdhui).Modification!.EstVide);
    }

    /* ------------------------------------------------------------------ */
    /* Recherche                                                           */
    /* ------------------------------------------------------------------ */

    [Theory]
    [InlineData("", typeof(RecherchePatient.Tous))]
    [InlineData("   ", typeof(RecherchePatient.Tous))]
    [InlineData("'", typeof(RecherchePatient.Tous))]
    [InlineData("+", typeof(RecherchePatient.Aucun))]
    [InlineData("+225", typeof(RecherchePatient.Aucun))]
    public void Recherche_vide_ou_sans_chiffre_utile(string q, Type attendu) => Assert.IsType(attendu, ReglesPatients.AnalyserRecherche(q));

    [Theory]
    [InlineData("07 08 12", "070812")]
    [InlineData("3456", "3456")]
    [InlineData("+225 07 47 90", "074790")]        // « + » : indicatif retiré
    [InlineData("2250747", "2250747")]             // sans « + » et 10 chiffres au plus : gardé
    [InlineData("225 07 47 90 11 23", "0747901123")] // plus de 10 chiffres : indicatif retiré
    [InlineData("07.47-90", "074790")]
    public void Recherche_de_chiffres(string q, string suite) =>
        Assert.Equal(suite, Assert.IsType<RecherchePatient.Chiffres>(ReglesPatients.AnalyserRecherche(q)).Suite);

    [Theory]
    [InlineData("kou", new[] { "kou" })]
    [InlineData("Aya  KOU", new[] { "aya", "kou" })]
    [InlineData("N’Guess", new[] { "nguess" })]
    [InlineData("Marie-Laure", new[] { "marie", "laure" })]
    [InlineData("Mariétou", new[] { "marietou" })]
    [InlineData("07 abc", new[] { "07", "abc" })]
    public void Recherche_par_mots_normalises(string q, string[] mots) =>
        Assert.Equal(mots, Assert.IsType<RecherchePatient.Mots>(ReglesPatients.AnalyserRecherche(q)).Debuts);

    [Fact]
    public void Formes_stockees()
    {
        Assert.Equal(" nguessan kouassi affoue marie laure", ReglesPatients.FormeRecherche("N’Guessan", "Kouassi Affoué Marie-Laure"));
        Assert.Equal("kouassi|aya|1981-03-14", ReglesPatients.CleIdentite("KOUASSI", "Aya", new DateOnly(1981, 3, 14)));
    }

    /* ------------------------------------------------------------------ */
    /* Doublons                                                            */
    /* ------------------------------------------------------------------ */

    [Fact]
    public void Doublon_d_identite_sans_accent_ni_casse_ni_apostrophe()
    {
        var p = Existant(640, nom: "N’Dri", prenoms: "Jean-Marc");
        var d = Assert.Single(ReglesPatients.DetecterDoublons(Dossier(nom: "ndri", prenoms: "JEAN MARC"), [p]));
        Assert.Equal([MotifDoublon.Identite], d.Motifs);
    }

    [Fact]
    public void Meme_nom_avec_d_autres_prenoms_ne_suffit_pas() =>
        Assert.Empty(ReglesPatients.DetecterDoublons(Dossier(prenoms: "Ama"), [Existant(1)]));

    [Fact]
    public void Doublon_de_telephone_et_exclusion_du_patient_modifie()
    {
        var p = Existant(87, nom: "Traoré", prenoms: "Ibrahim", tel: "+2250708123456");
        Assert.Equal([MotifDoublon.Telephone], Assert.Single(ReglesPatients.DetecterDoublons(Dossier(nom: "Zadi"), [p])).Motifs);
        Assert.Empty(ReglesPatients.DetecterDoublons(Dossier(nom: "Zadi"), [p], exclure: p.Id));
    }

    [Fact]
    public void Ordre_les_deux_motifs_d_abord_puis_nom_sans_accent()
    {
        var telephoneSeul = Existant(3, nom: "Ébah", prenoms: "Paul", tel: "+2250708123456");
        var identiteSeule = Existant(2, nom: "Kouassi", prenoms: "Aya");
        var lesDeux = Existant(9, nom: "Kouassi", prenoms: "Aya", tel: "+2250708123456");
        var autreTelephone = Existant(4, nom: "eba", prenoms: "Zoé", tel: "+2250708123456");
        var doublons = ReglesPatients.DetecterDoublons(Dossier(), [identiteSeule, telephoneSeul, lesDeux, autreTelephone]);
        Assert.Equal([9, 4, 3, 2], doublons.Select(d => d.Patient.Numero));
        Assert.Equal([MotifDoublon.Telephone, MotifDoublon.Identite], doublons[0].Motifs);
    }

    [Fact]
    public void Controle_a_la_modification_seulement_si_identite_ou_telephone_change()
    {
        var avant = Dossier();
        Assert.False(ReglesPatients.DoitControlerDoublons(avant, avant with { Nom = "KOUASSI", Adresse = "Cocody" }));
        Assert.False(ReglesPatients.DoitControlerDoublons(avant, avant with { Sexe = Sexe.Homme }));
        Assert.True(ReglesPatients.DoitControlerDoublons(avant, avant with { Telephone = "+2250505050505" }));
        Assert.True(ReglesPatients.DoitControlerDoublons(avant, avant with { Prenoms = "Ama" }));
        Assert.True(ReglesPatients.DoitControlerDoublons(avant, avant with { DateNaissance = new DateOnly(1981, 3, 15) }));
    }

    [Fact]
    public void Confirmation_complete_exigee()
    {
        var a = new Doublon(Existant(1), [MotifDoublon.Identite]);
        var b = new Doublon(Existant(2), [MotifDoublon.Telephone]);
        Assert.True(ReglesPatients.DoublonsConfirmes([], []));
        Assert.False(ReglesPatients.DoublonsConfirmes([a, b], [a.Patient.Id.ToString()]));
        Assert.True(ReglesPatients.DoublonsConfirmes([a, b], [a.Patient.Id.ToString().ToUpperInvariant(), b.Patient.Id.ToString(), "p-412"]));
    }

    [Theory]
    [InlineData("p-412", true)]
    [InlineData("0193f7a0-0001-7000-8000-000000000412", true)]
    [InlineData("p.412", false)]
    [InlineData("", false)]
    public void Identifiant_confirme(string id, bool valide) => Assert.Equal(valide, ReglesPatients.IdentifiantConfirmeValide(id));

    /* ------------------------------------------------------------------ */
    /* Repères et historique                                               */
    /* ------------------------------------------------------------------ */

    private static readonly DateTimeOffset Maintenant = new(2026, 12, 7, 9, 20, 0, TimeSpan.Zero);
    private static readonly MedecinResume Medecin = new(Guid.CreateVersion7(), "N’Guessan", "Paul", "Médecine générale");

    private static RdvDuPatient Rdv(int minutes, StatutRdv statut, Guid? id = null) => new(
        id ?? Guid.CreateVersion7(), Guid.Empty, Medecin, Maintenant.AddMinutes(minutes), Maintenant.AddMinutes(minutes + 30), "Consultation", null,
        statut, null, null, false, "Yapi Adjoua", Maintenant.AddDays(-30), null, "1");

    [Fact]
    public void Reperes_dernier_hors_annules_prochain_planifie_a_partir_de_maintenant()
    {
        var annuleRecent = Rdv(-10, StatutRdv.Annule);
        var absent = Rdv(-60, StatutRdv.Absent);
        var honore = Rdv(-600, StatutRdv.Honore);
        var maintenantPile = Rdv(0, StatutRdv.Planifie);
        var plusTard = Rdv(60, StatutRdv.Planifie);
        var annuleAVenir = Rdv(1, StatutRdv.Annule);
        var (dernier, prochain) = ReglesPatients.Reperes([honore, annuleRecent, plusTard, absent, annuleAVenir, maintenantPile], Maintenant);
        Assert.Equal(new RepereRdv(absent.Id, absent.Debut, StatutRdv.Absent), dernier);
        Assert.Equal(maintenantPile.Id, prochain!.RendezVousId);

        var (aucunDernier, aucunProchain) = ReglesPatients.Reperes([annuleRecent, Rdv(30, StatutRdv.Honore)], Maintenant);
        Assert.Null(aucunDernier);
        Assert.Null(aucunProchain);
    }

    [Fact]
    public void Dernier_peut_etre_un_planifie_a_renseigner() =>
        Assert.Equal(StatutRdv.Planifie, ReglesPatients.Reperes([Rdv(-1, StatutRdv.Planifie)], Maintenant).Dernier!.Statut);

    [Fact]
    public void Historique_trie_et_derniere_visite_honoree_avant_maintenant()
    {
        var a = Rdv(-60, StatutRdv.Honore, new Guid("00000000-0000-0000-0000-00000000000a"));
        var b = Rdv(-60, StatutRdv.Absent, new Guid("00000000-0000-0000-0000-00000000000b"));
        var futurHonore = Rdv(120, StatutRdv.Honore);
        var ancien = Rdv(-6000, StatutRdv.Honore);
        Assert.Equal([futurHonore.Id, b.Id, a.Id, ancien.Id], ReglesPatients.TrierHistorique([ancien, a, futurHonore, b]).Select(r => r.Id));
        Assert.Equal(a.Id, ReglesPatients.DerniereVisite([ancien, a, futurHonore, b], Maintenant)!.Id);
        Assert.Null(ReglesPatients.DerniereVisite([futurHonore, b], Maintenant));
    }

    /* ------------------------------------------------------------------ */
    /* Journal                                                             */
    /* ------------------------------------------------------------------ */

    [Fact]
    public void Diff_creation_puis_modification_avec_valeurs_affichees()
    {
        var avant = Dossier() with { Adresse = "Cocody Angré" };
        var (creation, rienInchange) = FormatPatient.Diff(null, avant);
        Assert.Equal(["nom", "prenoms", "sexe", "dateNaissance", "telephone", "adresse"], creation.Select(c => c.Champ));
        Assert.All(creation, c => Assert.Null(c.Avant));
        Assert.Equal("14/03/1981", creation[3].Apres);
        Assert.Equal("+225 07 08 12 34 56", creation[4].Apres);
        Assert.Empty(rienInchange);

        var (changements, inchanges) = FormatPatient.Diff(avant, avant with { Adresse = "Bingerville" });
        var c = Assert.Single(changements);
        Assert.Equal(("adresse", "Adresse", "Cocody Angré", "Bingerville"), (c.Champ, c.Libelle, c.Avant, c.Apres));
        Assert.Equal("+225 07 08 12 34 56", inchanges.Single(i => i.Libelle == "Téléphone").Valeur);
        Assert.Equal(5, inchanges.Count);
    }

    [Fact]
    public void Action_ligne_de_doublons_et_libelle()
    {
        Assert.Equal("Création de patient", FormatPatient.ActionAudit(creation: true, doublonConfirme: false));
        Assert.Equal("Modification de patient malgré un doublon possible", FormatPatient.ActionAudit(creation: false, doublonConfirme: true));
        var ligne = FormatPatient.LigneDoublons([
            new Doublon(Existant(412), [MotifDoublon.Identite]),
            new Doublon(Existant(87), [MotifDoublon.Telephone, MotifDoublon.Identite])]);
        Assert.Equal("Doublon possible confirmé", ligne.Libelle);
        Assert.Equal("P-00412 (mêmes nom, prénoms et date de naissance) ; P-00087 (même téléphone, mêmes nom, prénoms et date de naissance)", ligne.Apres);
        Assert.Equal("Kouassi Aya · n° P-00412", FormatPatient.LibelleAudit("Kouassi", "Aya", 412));
        Assert.Equal("P-100000", FormatPatient.NumeroDossier(100_000));
    }
}
