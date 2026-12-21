using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

public class EmailTests
{
    [Theory]
    [InlineData("  S.Kouadio@LesPalmiers.CI ", "s.kouadio@lespalmiers.ci")]
    [InlineData("secretariat@lespalmiers.ci", "secretariat@lespalmiers.ci")]
    public void Normalise_espaces_et_casse(string saisi, string attendu) => Assert.Equal(attendu, Email.Normaliser(saisi));
}

public class MotDePasseTemporaireTests
{
    [Fact]
    public void Forme_mot_tiret_quatre_chiffres_avec_un_tirage_fixe()
    {
        // Premier tirage : index du mot ; second : 9000 valeurs décalées de 1000.
        var tirages = new Queue<int>([0, 3827]);
        Assert.Equal("Baobab-4827", MotDePasseTemporaire.Generer(_ => tirages.Dequeue()));
    }

    [Fact]
    public void Bornes_des_chiffres_1000_et_9999()
    {
        Assert.Equal("Ebene-1000", MotDePasseTemporaire.Generer(n => n == 9000 ? 0 : n - 1));
        Assert.Equal("Ebene-9999", MotDePasseTemporaire.Generer(n => n - 1));
    }

    [Fact]
    public void Seize_mots_comme_le_front() => Assert.Equal(16, MotDePasseTemporaire.Mots.Count);

    [Fact]
    public void Un_temporaire_genere_respecte_les_regles_du_mot_de_passe_sauf_la_longueur_qui_n_est_pas_exigee()
    {
        // Le temporaire n'est pas soumis aux règles du mot de passe choisi (il doit seulement être dicté) :
        // ce test documente qu'il contient bien une majuscule et des chiffres.
        var temporaire = MotDePasseTemporaire.Generer(System.Security.Cryptography.RandomNumberGenerator.GetInt32);
        Assert.Matches(@"^\p{Lu}[a-z]+-\d{4}$", temporaire);
    }
}

public class ReglesSessionTests
{
    private static readonly DateTimeOffset Ouverture = new(2026, 12, 7, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Inactivite_de_trente_minutes_tant_que_le_plafond_est_loin()
    {
        var fin = ReglesSession.FinSession(Ouverture);
        Assert.Equal(Ouverture.AddHours(8), fin);
        Assert.Equal(Ouverture.AddMinutes(40), ReglesSession.FinRafraichissement(Ouverture.AddMinutes(10), fin));
    }

    [Fact]
    public void Le_plafond_de_huit_heures_l_emporte_sur_l_inactivite()
    {
        var fin = ReglesSession.FinSession(Ouverture);
        Assert.Equal(fin, ReglesSession.FinRafraichissement(Ouverture.AddHours(7).AddMinutes(50), fin));
        Assert.Equal(fin, ReglesSession.FinJetonAcces(Ouverture.AddHours(7).AddMinutes(55), fin));
    }

    [Fact]
    public void Jeton_d_acces_de_quinze_minutes() =>
        Assert.Equal(Ouverture.AddMinutes(15), ReglesSession.FinJetonAcces(Ouverture, ReglesSession.FinSession(Ouverture)));
}

public class UtilisateurTests
{
    private static Utilisateur Compte() => new() { NomComplet = "Dr Koné Mariam", Email = "m.kone@lespalmiers.ci", EmpreinteMotDePasse = "x" };

    [Fact]
    public void Temporaire_expire_a_l_instant_exact_de_fin()
    {
        var fin = new DateTimeOffset(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);
        var u = Compte();
        u.TemporaireExpireLe = fin;
        Assert.False(u.TemporaireExpire(fin.AddTicks(-1)));
        Assert.True(u.TemporaireExpire(fin));
        u.TemporaireExpireLe = null;
        Assert.False(u.TemporaireExpire(fin));
    }

    [Fact]
    public void Revoquer_les_sessions_fait_avancer_la_generation()
    {
        var u = Compte();
        u.RevoquerSessions();
        Assert.Equal(2, u.GenerationSession);
    }

    [Theory]
    [InlineData(1, "1ʳᵉ")]
    [InlineData(2, "2ᵉ")]
    [InlineData(5, "5ᵉ")]
    public void Ordinal_feminin(int rang, string attendu) => Assert.Equal(attendu, Libelles.OrdinalFeminin(rang));
}
