namespace CliniRdv.Domaine.Comptes;

/// <summary>
/// Suivi des connexions d'un compte, rangé hors de la ligne <see cref="Utilisateur"/> (table <c>connexions_comptes</c>) :
/// une connexion ne modifie que cette ligne, et la version du compte (celle qu'un Admin a peut-être ouverte) ne change pas.
/// </summary>
public sealed class ConnexionCompte
{
    public DateTimeOffset? DerniereLe { get; set; }
}
