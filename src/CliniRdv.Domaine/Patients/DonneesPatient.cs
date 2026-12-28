namespace CliniRdv.Domaine.Patients;

/// <summary>
/// Champs saisis d'un dossier patient, validés et normalisés (<c>DonneesPatient</c> du front) : espaces nettoyés,
/// téléphone en E.164, adresse <c>null</c> si vide.
/// </summary>
public sealed record DonneesPatient(string Nom, string Prenoms, Sexe Sexe, DateOnly DateNaissance, string Telephone, string? Adresse);

/// <summary>
/// Corps validé d'un PATCH : seulement les champs présents (<c>null</c> = absent). L'adresse peut être présente et
/// <c>null</c> (effacée) : <see cref="AdressePresente"/> le distingue d'une adresse absente du corps.
/// </summary>
public sealed record ModificationPatient(
    string? Nom = null,
    string? Prenoms = null,
    Sexe? Sexe = null,
    DateOnly? DateNaissance = null,
    string? Telephone = null,
    bool AdressePresente = false,
    string? Adresse = null)
{
    /// <summary>Aucun champ connu dans le corps (la route répond 400).</summary>
    public bool EstVide => Nom is null && Prenoms is null && Sexe is null && DateNaissance is null && Telephone is null && !AdressePresente;

    /// <summary>Le dossier après modification : les champs absents gardent leur valeur (<c>{ ...avant, ...patch }</c>).</summary>
    public DonneesPatient AppliquerA(DonneesPatient avant)
    {
        ArgumentNullException.ThrowIfNull(avant);
        return new DonneesPatient(
            Nom ?? avant.Nom,
            Prenoms ?? avant.Prenoms,
            Sexe ?? avant.Sexe,
            DateNaissance ?? avant.DateNaissance,
            Telephone ?? avant.Telephone,
            AdressePresente ? Adresse : avant.Adresse);
    }
}
