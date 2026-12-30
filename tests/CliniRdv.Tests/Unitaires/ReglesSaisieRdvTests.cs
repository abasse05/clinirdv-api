using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Corps des routes de RDV (lib/prise-rdv.ts, routes d'annulation et de statut) : formes, bornes, ordre des erreurs.</summary>
public class ReglesSaisieRdvTests
{
    private static readonly string IdPatient = Guid.CreateVersion7().ToString();
    private static readonly string IdMedecin = Guid.CreateVersion7().ToString();

    private static Func<string, ValeurJson> Corps(Dictionary<string, ValeurJson> champs) =>
        nom => champs.TryGetValue(nom, out var v) ? v : ValeurJson.Absente;

    private static Dictionary<string, ValeurJson> Valide() => new()
    {
        ["patientId"] = ValeurJson.Chaine(IdPatient),
        ["medecinId"] = ValeurJson.Chaine(IdMedecin),
        ["debut"] = ValeurJson.Chaine("2026-12-08T10:00:00Z"),
        ["motif"] = ValeurJson.Chaine("Consultation"),
    };

    [Theory]
    [InlineData("2026-12-08T10:00Z")]
    [InlineData("2026-12-08T10:00:00Z")]
    [InlineData("2026-12-08T10:00:00.5Z")]
    [InlineData("2026-12-08T10:00:00.000Z")]
    public void Instants_iso_utc_acceptes(string valeur)
    {
        Assert.True(ReglesSaisieRdv.EssayerLireInstant(valeur, out var instant));
        Assert.Equal(TimeSpan.Zero, instant.Offset);
        Assert.Equal(new DateTime(2026, 12, 8, 10, 0, 0), new DateTime(instant.Year, instant.Month, instant.Day, instant.Hour, instant.Minute, 0));
    }

    [Theory]
    [InlineData("2026-12-08T10:00:00+00:00")]
    [InlineData("2026-12-08T10:00:00")]
    [InlineData("2026-12-08 10:00:00Z")]
    [InlineData("2026-12-08T10:00:00.1234Z")]
    [InlineData("2026-02-30T10:00:00Z")]
    [InlineData("2026-12-08T24:00:00Z")]
    [InlineData("٢٠٢٦-12-08T10:00:00Z")]
    [InlineData("")]
    [InlineData(null)]
    public void Instants_refuses(string? valeur) => Assert.False(ReglesSaisieRdv.EssayerLireInstant(valeur, out _));

    [Fact]
    public void Demande_valide_nettoyee()
    {
        var champs = Valide();
        champs["motif"] = ValeurJson.Chaine("  Suivi   tension ");
        champs["precisions"] = ValeurJson.Chaine("   ");
        var (demande, erreurs) = ReglesSaisieRdv.LireDemande(Corps(champs));
        Assert.Empty(erreurs);
        Assert.Equal(new DemandeRdv(Guid.Parse(IdPatient), Guid.Parse(IdMedecin), new DateTimeOffset(2026, 12, 8, 10, 0, 0, TimeSpan.Zero),
            "Suivi tension", null, false), demande);

        champs["precisions"] = ValeurJson.Chaine("  À jeun  ");
        champs["rappelSms"] = ValeurJson.DeBooleen(true);
        (demande, _) = ReglesSaisieRdv.LireDemande(Corps(champs));
        Assert.Equal(("À jeun", true), (demande!.Precisions, demande.RappelSms));
    }

    [Fact]
    public void Corps_vide_quatre_erreurs_dans_l_ordre_des_champs()
    {
        var (demande, erreurs) = ReglesSaisieRdv.LireDemande(_ => ValeurJson.Absente);
        Assert.Null(demande);
        Assert.Equal(
            [
                new("patientId", "Patient manquant ou invalide."),
                new("medecinId", "Médecin manquant ou invalide."),
                new("debut", "Début manquant ou invalide (instant ISO 8601 en UTC)."),
                new ErreurChamp("motif", "Indiquez le motif du rendez-vous."),
            ], erreurs);
    }

    [Fact]
    public void Types_invalides_une_erreur_par_champ()
    {
        var (_, erreurs) = ReglesSaisieRdv.LireDemande(nom => nom switch
        {
            "patientId" => ValeurJson.Chaine("p-087"),        // forme du front, pas un GUID
            "medecinId" => ValeurJson.Autre,
            "debut" => ValeurJson.Chaine("demain"),
            "motif" => ValeurJson.Chaine("   "),
            "precisions" => ValeurJson.Autre,
            "rappelSms" => ValeurJson.Chaine("oui"),
            _ => ValeurJson.Absente,
        });
        Assert.Equal(["patientId", "medecinId", "debut", "motif", "precisions", "rappelSms"], erreurs.Select(e => e.Champ));
        Assert.Equal("Les précisions doivent être un texte.", erreurs[4].Message);
        Assert.Equal("« rappelSms » doit valoir true ou false.", erreurs[5].Message);
    }

    [Fact]
    public void Bornes_du_motif_et_des_precisions()
    {
        var champs = Valide();
        champs["motif"] = ValeurJson.Chaine(new string('m', 120));
        champs["precisions"] = ValeurJson.Chaine(new string('p', 250));
        Assert.Empty(ReglesSaisieRdv.LireDemande(Corps(champs)).Erreurs);

        champs["motif"] = ValeurJson.Chaine(new string('m', 121));
        champs["precisions"] = ValeurJson.Chaine(new string('p', 251));
        Assert.Equal(
            [
                new("motif", "Le motif ne doit pas dépasser 120 caractères."),
                new ErreurChamp("precisions", "Les précisions ne doivent pas dépasser 250 caractères."),
            ], ReglesSaisieRdv.LireDemande(Corps(champs)).Erreurs);
    }

    [Fact]
    public void Precisions_nulles_acceptees()
    {
        var champs = Valide();
        champs["precisions"] = ValeurJson.Nulle;
        Assert.Null(ReglesSaisieRdv.LireDemande(Corps(champs)).Demande!.Precisions);
    }

    [Fact]
    public void Debut_de_la_reprogrammation()
    {
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 10, 30, 0, TimeSpan.Zero), ReglesSaisieRdv.LireDebut(ValeurJson.Chaine("2026-12-08T10:30Z")));
        Assert.Null(ReglesSaisieRdv.LireDebut(ValeurJson.Absente));
        Assert.Null(ReglesSaisieRdv.LireDebut(ValeurJson.Autre));
    }

    [Fact]
    public void Statut_cible_honore_ou_absent_casse_comprise()
    {
        Assert.Equal(StatutRdv.Honore, ReglesSaisieRdv.LireStatutCible(ValeurJson.Chaine("Honore")));
        Assert.Equal(StatutRdv.Absent, ReglesSaisieRdv.LireStatutCible(ValeurJson.Chaine("Absent")));
        Assert.Null(ReglesSaisieRdv.LireStatutCible(ValeurJson.Chaine("honore")));
        Assert.Null(ReglesSaisieRdv.LireStatutCible(ValeurJson.Chaine("Annule")));
        Assert.Null(ReglesSaisieRdv.LireStatutCible(ValeurJson.Chaine("Planifie")));
        Assert.Null(ReglesSaisieRdv.LireStatutCible(ValeurJson.DeBooleen(true)));
        Assert.Null(ReglesSaisieRdv.LireStatutCible(ValeurJson.Absente));
    }

    [Fact]
    public void Annulation_valide()
    {
        var (demande, erreur) = ReglesSaisieRdv.LireAnnulation(ValeurJson.Chaine("ErreurSaisie"), ValeurJson.Chaine("  Doublon  "), ValeurJson.DeBooleen(true));
        Assert.Null(erreur);
        Assert.Equal(new DemandeAnnulation(MotifAnnulation.ErreurSaisie, "Doublon", true), demande);
        (demande, _) = ReglesSaisieRdv.LireAnnulation(ValeurJson.Chaine("Autre"), ValeurJson.Chaine("  "), ValeurJson.Absente);
        Assert.Equal(new DemandeAnnulation(MotifAnnulation.Autre, null, false), demande);
        (demande, _) = ReglesSaisieRdv.LireAnnulation(ValeurJson.Chaine("Autre"), ValeurJson.Chaine(new string('c', 250)), ValeurJson.Absente);
        Assert.Equal(250, demande!.Commentaire!.Length);
    }

    [Fact]
    public void Annulation_premier_refus_dans_l_ordre()
    {
        Assert.Equal(ReglesSaisieRdv.MotifAnnulationInvalide,
            ReglesSaisieRdv.LireAnnulation(ValeurJson.Chaine("demande-patient"), ValeurJson.Autre, ValeurJson.Autre).Erreur);
        Assert.Equal(ReglesSaisieRdv.MotifAnnulationInvalide,
            ReglesSaisieRdv.LireAnnulation(ValeurJson.Absente, ValeurJson.Absente, ValeurJson.Absente).Erreur);
        Assert.Equal("Le commentaire doit être un texte.",
            ReglesSaisieRdv.LireAnnulation(ValeurJson.Chaine("Autre"), ValeurJson.Autre, ValeurJson.Autre).Erreur);
        Assert.Equal("Le commentaire ne doit pas dépasser 250 caractères.",
            ReglesSaisieRdv.LireAnnulation(ValeurJson.Chaine("Autre"), ValeurJson.Chaine(new string('c', 251)), ValeurJson.Autre).Erreur);
        Assert.Equal("« prevenirPatient » doit valoir true ou false.",
            ReglesSaisieRdv.LireAnnulation(ValeurJson.Chaine("Autre"), ValeurJson.Nulle, ValeurJson.Nulle).Erreur);
    }

    [Fact]
    public void Nettoyage_des_espaces() => Assert.Equal("Suivi de grossesse", ReglesSaisieRdv.Nettoyer("\t Suivi  de\n grossesse  "));
}
