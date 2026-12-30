namespace CliniRdv.Domaine.Regles;

/// <summary>Nature d'un champ reçu dans un corps JSON, comme le distingue <c>typeof</c> côté front.</summary>
public enum GenreValeur
{
    /// <summary>Propriété absente (<c>undefined</c>).</summary>
    Absente,

    Nulle,

    Texte,

    Booleen,

    /// <summary>Nombre, objet, tableau.</summary>
    Autre,
}

/// <summary>
/// Un champ d'un corps JSON, sans dépendre de System.Text.Json : les règles de saisie des RDV distinguent un champ absent
/// d'un champ <c>null</c> (« rappelSms » absent vaut faux, <c>null</c> est refusé), comme lib/prise-rdv.ts.
/// </summary>
public readonly record struct ValeurJson(GenreValeur Genre, string? Texte = null, bool Booleen = false)
{
    public static ValeurJson Absente => new(GenreValeur.Absente);

    public static ValeurJson Nulle => new(GenreValeur.Nulle);

    public static ValeurJson Autre => new(GenreValeur.Autre);

    public static ValeurJson Chaine(string texte) => new(GenreValeur.Texte, texte);

    public static ValeurJson DeBooleen(bool valeur) => new(GenreValeur.Booleen, Booleen: valeur);

    public bool EstTexte => Genre == GenreValeur.Texte;
}
