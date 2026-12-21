namespace CliniRdv.Domaine.Regles;

/// <summary>Adresse e-mail d'un compte (lib/comptes.ts : <c>normaliserEmail</c>, <c>EMAIL_MAX</c>).</summary>
public static class Email
{
    /// <summary>Longueur maximale, en unités UTF-16 comme <c>String.length</c> côté front.</summary>
    public const int LongueurMax = 320;

    /// <summary>E-mail comparable : espaces de début et de fin retirés, minuscules (unicité sans tenir compte de la casse).</summary>
    public static string Normaliser(string email) => email.Trim().ToLowerInvariant();
}
