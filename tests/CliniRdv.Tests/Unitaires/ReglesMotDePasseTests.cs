using CliniRdv.Domaine.Regles;

namespace CliniRdv.Tests.Unitaires;

/// <summary>Portage de lib/mot-de-passe.ts : mêmes bornes, mêmes messages, même ordre.</summary>
public class ReglesMotDePasseTests
{
    [Theory]
    [InlineData(null, "Choisissez un mot de passe.")]
    [InlineData("", "Choisissez un mot de passe.")]
    [InlineData("Abcdefgh1", "Le mot de passe doit contenir au moins 10 caractères.")]   // 9 caractères
    [InlineData("abcdefghi1", "Le mot de passe doit contenir au moins une majuscule.")]
    [InlineData("Abcdefghij", "Le mot de passe doit contenir au moins un chiffre.")]
    public void Refuse_avec_le_message_du_front(string? nouveau, string attendu) =>
        Assert.Equal(attendu, ReglesMotDePasse.Erreur(nouveau));

    [Fact]
    public void Accepte_dix_caracteres_avec_une_majuscule_et_un_chiffre() =>
        Assert.Null(ReglesMotDePasse.Erreur("Abcdefghi1"));

    [Fact]
    public void Borne_haute_256_acceptee_257_refusee()
    {
        var base256 = "A1" + new string('x', 254);
        Assert.Null(ReglesMotDePasse.Erreur(base256));
        Assert.Equal("256 caractères au plus.", ReglesMotDePasse.Erreur(base256 + "x"));
    }

    [Fact]
    public void Trop_long_passe_avant_les_autres_regles() =>
        Assert.Equal("256 caractères au plus.", ReglesMotDePasse.Erreur(new string('x', 257)));

    [Fact]
    public void Le_minimum_se_compte_en_caracteres_unicode_et_non_en_unites_utf16()
    {
        // 8 émojis (16 unités UTF-16) + « A1 » = 10 caractères : accepté, comme [...nouveau].length côté front.
        Assert.Null(ReglesMotDePasse.Erreur(string.Concat(Enumerable.Repeat("🌴", 8)) + "A1"));
        // 7 émojis + « A1 » = 9 caractères, malgré 16 unités UTF-16 : refusé.
        Assert.Equal("Le mot de passe doit contenir au moins 10 caractères.",
            ReglesMotDePasse.Erreur(string.Concat(Enumerable.Repeat("🌴", 7)) + "A1"));
    }

    [Theory]
    [InlineData("élèveÉcole1")]   // majuscule accentuée (\p{Lu})
    [InlineData("Abcdefghi١")]    // chiffre arabe-indien (\p{Nd})
    public void Majuscule_et_chiffre_au_sens_unicode(string nouveau) => Assert.Null(ReglesMotDePasse.Erreur(nouveau));

    [Fact]
    public void Identique_au_temporaire_puis_a_l_actuel_apres_les_regles_de_forme()
    {
        Assert.Equal("Choisissez un mot de passe différent du mot de passe temporaire.",
            ReglesMotDePasse.Erreur("Abcdefghi1", egalAuTemporaire: true));
        Assert.Equal("Choisissez un mot de passe différent de l’actuel.",
            ReglesMotDePasse.Erreur("Abcdefghi1", egalAActuel: true));
        // Une règle de forme l'emporte sur « identique ».
        Assert.Equal("Le mot de passe doit contenir au moins un chiffre.",
            ReglesMotDePasse.Erreur("Abcdefghij", egalAuTemporaire: true));
    }

    [Theory]
    [InlineData(null, ReglesMotDePasse.MessageActuelRequis)]
    [InlineData("", ReglesMotDePasse.MessageActuelRequis)]
    [InlineData("x", null)]
    public void Forme_du_mot_de_passe_actuel(string? actuel, string? attendu) =>
        Assert.Equal(attendu, ReglesMotDePasse.ErreurActuel(actuel));

    [Fact]
    public void Mot_de_passe_actuel_trop_long() =>
        Assert.Equal("256 caractères au plus.", ReglesMotDePasse.ErreurActuel(new string('x', 257)));
}
