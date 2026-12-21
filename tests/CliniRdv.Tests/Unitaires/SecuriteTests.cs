using CliniRdv.Api.Http;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Infrastructure.Securite;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Primitives;

namespace CliniRdv.Tests.Unitaires;

public class CleBffTests
{
    private static readonly byte[][] Cles = [ProtectionBff.Empreinte("cle-courante-0123456789abcdef0123"), ProtectionBff.Empreinte("cle-precedente-0123456789abcdef01")];

    [Theory]
    [InlineData("cle-courante-0123456789abcdef0123", true)]
    [InlineData("cle-precedente-0123456789abcdef01", true)]   // rotation : l'ancienne clé reste acceptée
    [InlineData("cle-courante-0123456789abcdef012", false)]
    [InlineData("", false)]
    public void Compare_la_cle_presentee(string presentee, bool attendu) =>
        Assert.Equal(attendu, ProtectionBff.CleValide(new StringValues(presentee), Cles));

    [Fact]
    public void Refuse_absente_ou_multiple()
    {
        Assert.False(ProtectionBff.CleValide(StringValues.Empty, Cles));
        Assert.False(ProtectionBff.CleValide(new StringValues(["cle-courante-0123456789abcdef0123", "autre"]), Cles));
    }
}

public class JetonOpaqueTests
{
    [Fact]
    public void Quarante_trois_caracteres_base64url_et_empreinte_reproductible()
    {
        var (brut, empreinte) = JetonOpaque.Generer();
        Assert.Equal(JetonOpaque.Longueur, brut.Length);
        Assert.Matches("^[A-Za-z0-9_-]+$", brut);
        Assert.Equal(empreinte, JetonOpaque.EmpreinteSiBienForme(brut));
        Assert.Equal(32, empreinte.Length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("trop-court")]
    [InlineData("!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!!")]
    public void Un_jeton_mal_forme_n_a_pas_d_empreinte(string? brut) => Assert.Null(JetonOpaque.EmpreinteSiBienForme(brut));
}

public class HacheurMotDePasseTests
{
    private static readonly HacheurMotDePasse Hacheur = new();

    private static Utilisateur Compte(string empreinte) => new() { NomComplet = "Yapi Adjoua", Email = "secretariat@lespalmiers.ci", EmpreinteMotDePasse = empreinte };

    [Fact]
    public void Verifie_un_mot_de_passe_et_refuse_un_autre()
    {
        var u = Compte(Hacheur.Hacher("Palmiers2026!"));
        Assert.Equal(VerificationMotDePasse.Valide, Hacheur.Verifier(u, "Palmiers2026!"));
        Assert.Equal(VerificationMotDePasse.Echec, Hacheur.Verifier(u, "palmiers2026!"));
    }

    [Fact]
    public void Compte_inconnu_toujours_refuse() => Assert.Equal(VerificationMotDePasse.Echec, Hacheur.Verifier(null, "Palmiers2026!"));

    [Fact]
    public void Forme_unicode_indifferente()
    {
        var u = Compte(Hacheur.Hacher("Café-2026X"));        // « é » précomposé
        Assert.Equal(VerificationMotDePasse.Valide, Hacheur.Verifier(u, "Café-2026X")); // « e » + accent combinant
    }

    [Fact]
    public void Une_empreinte_moins_couteuse_est_a_recalculer()
    {
        var ancienne = new PasswordHasher<Utilisateur>().HashPassword(null!, "Palmiers2026!"); // 100 000 itérations
        Assert.Equal(VerificationMotDePasse.ValideARehacher, Hacheur.Verifier(Compte(ancienne), "Palmiers2026!"));
    }
}
