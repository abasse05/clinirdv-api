namespace CliniRdv.Domaine.Medecins;

/// <summary>
/// Plage de consultation d'un jour de la semaine : <paramref name="Jour"/> de 1 (lundi) à 6 (samedi), heures locales
/// d'Abidjan (UTC+0). Au plus deux plages par jour ; l'écart entre elles est la pause (règles : <c>ReglesHoraires</c>).
/// Objet valeur : deux plages aux mêmes valeurs sont égales (record).
/// </summary>
public sealed record PlageHoraire(int Jour, TimeOnly Debut, TimeOnly Fin);
