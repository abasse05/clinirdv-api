using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Règles du créneau demandé, à la prise d'un RDV et à sa reprogrammation (portage de lib/regles-creneau.ts, même
/// ordre et mêmes bornes ; regles-rendez-vous.md § 12 et 13). « Maintenant » est toujours passé en paramètre.
/// <para>Un créneau réservable :</para>
/// <list type="number">
/// <item>médecin actif ;</item>
/// <item>début strictement après maintenant (un créneau qui commence maintenant est déjà passé) ;</item>
/// <item>jamais le dimanche ;</item>
/// <item>au plus 90 jours après aujourd'hui (le 90ᵉ jour est permis, le 91ᵉ refusé) ;</item>
/// <item>un début de la grille du médecin : dans une de ses plages du jour, aligné sur la durée de créneau à partir du
///   début de la plage, et fini avant la fin de la plage (donc jamais pendant la pause).</item>
/// </list>
/// L'occupation se contrôle ensuite, par chevauchement : aucun RDV non annulé du médecin, puis aucun du patient (quel
/// que soit le médecin). Deux RDV bout à bout ne se chevauchent pas. Abidjan est en UTC+0 : l'heure locale des horaires
/// est l'heure UTC (<see cref="JourClinique"/>).
/// </summary>
public static class ReglesCreneau
{
    /// <summary>Un RDV se prend au plus 90 jours à l'avance (jour du RDV ≤ aujourd'hui + 90).</summary>
    public const int ReservationMaxJours = 90;

    /// <summary>Nombre de créneaux proposés avec un 409 <c>creneau-pris</c>.</summary>
    public const int NombreProposes = 3;

    public static DateOnly DernierJourReservable(DateOnly aujourdhui) => aujourdhui.AddDays(ReservationMaxJours);

    /// <summary>Débuts des créneaux de la grille d'un médecin actif un jour donné, triés, sans doublon.</summary>
    public static IReadOnlyList<DateTimeOffset> GrilleDuJour(Medecin medecin, DateOnly jour)
    {
        ArgumentNullException.ThrowIfNull(medecin);
        if (!medecin.Actif || medecin.DureeCreneau <= 0) return [];
        var jourSemaine = jour.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)jour.DayOfWeek;
        var minuit = new DateTimeOffset(jour.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var debuts = new SortedSet<DateTimeOffset>();
        foreach (var plage in medecin.Horaires.Where(h => h.Jour == jourSemaine))
        {
            var fin = Minutes(plage.Fin);
            for (var m = Minutes(plage.Debut); m + medecin.DureeCreneau <= fin; m += medecin.DureeCreneau) debuts.Add(minuit.AddMinutes(m));
        }
        return [.. debuts];
    }

    /// <summary>Fin d'un créneau qui commence à <paramref name="debut"/> : début + durée de créneau du médecin.</summary>
    public static DateTimeOffset Fin(Medecin medecin, DateTimeOffset debut)
    {
        ArgumentNullException.ThrowIfNull(medecin);
        return debut.AddMinutes(medecin.DureeCreneau);
    }

    /// <summary>
    /// Première règle qui refuse le créneau (<c>refusCreneau</c>), dans cet ordre : <c>medecin-inactif</c>,
    /// <c>creneau-passe</c>, <c>creneau-dimanche</c>, <c>creneau-trop-loin</c>, <c>creneau-hors-horaires</c> ; sinon <c>null</c>.
    /// </summary>
    public static RaisonRefus? Refus(Medecin medecin, DateTimeOffset debut, DateTimeOffset maintenant)
    {
        ArgumentNullException.ThrowIfNull(medecin);
        if (!medecin.Actif) return RaisonRefus.MedecinInactif;
        if (debut <= maintenant) return RaisonRefus.CreneauPasse;
        if (JourClinique.JourSemaine(debut) == 7) return RaisonRefus.CreneauDimanche;
        var jour = JourClinique.Jour(debut);
        if (jour.DayNumber - JourClinique.Jour(maintenant).DayNumber > ReservationMaxJours) return RaisonRefus.CreneauTropLoin;
        if (!GrilleDuJour(medecin, jour).Contains(debut)) return RaisonRefus.CreneauHorsHoraires;
        return null;
    }

    /// <summary>[debut, fin[ et le RDV se chevauchent-ils ? Deux RDV bout à bout, non.</summary>
    public static bool Chevauche(Rdv rdv, DateTimeOffset debut, DateTimeOffset fin)
    {
        ArgumentNullException.ThrowIfNull(rdv);
        return rdv.Debut < fin && rdv.Fin > debut;
    }

    /// <summary>RDV non annulé du médecin qui chevauche [debut, fin[ (hors <paramref name="saufId"/>), ou <c>null</c>.</summary>
    public static Rdv? RdvSurCreneau(Guid medecinId, DateTimeOffset debut, DateTimeOffset fin, IEnumerable<Rdv> rdvs, Guid? saufId = null) =>
        rdvs.FirstOrDefault(r => r.Id != saufId && r.MedecinId == medecinId && r.Statut != StatutRdv.Annule && Chevauche(r, debut, fin));

    /// <summary>RDV non annulé du patient, avec n'importe quel médecin, qui chevauche [debut, fin[ (hors <paramref name="saufId"/>).</summary>
    public static Rdv? RdvDuPatientSurCreneau(Guid patientId, DateTimeOffset debut, DateTimeOffset fin, IEnumerable<Rdv> rdvs, Guid? saufId = null) =>
        rdvs.FirstOrDefault(r => r.Id != saufId && r.PatientId == patientId && r.Statut != StatutRdv.Annule && Chevauche(r, debut, fin));

    /// <summary>Tous les créneaux de la grille d'un médecin un jour donné, libres ou pris (les passés compris).</summary>
    public static IReadOnlyList<Creneau> CreneauxDuJour(Medecin medecin, DateOnly jour, IEnumerable<Rdv> rdvs)
    {
        ArgumentNullException.ThrowIfNull(medecin);
        var liste = rdvs as IReadOnlyCollection<Rdv> ?? [.. rdvs];
        return [.. GrilleDuJour(medecin, jour).Select(debut =>
        {
            var fin = Fin(medecin, debut);
            return new Creneau(debut, fin, RdvSurCreneau(medecin.Id, debut, fin, liste) is null);
        })];
    }

    /// <summary>
    /// Prochains créneaux libres et réservables du médecin à partir de <paramref name="apartir"/> (inclus) : jamais
    /// passés ni le dimanche, au plus 90 jours après aujourd'hui, et au plus jusqu'au jour <paramref name="au"/> s'il est
    /// donné. Sert aux propositions d'un 409 <c>creneau-pris</c> : le RDV déplacé occupe encore son créneau, qui n'est
    /// donc jamais proposé.
    /// </summary>
    public static IReadOnlyList<Creneau> ProchainsLibres(Medecin medecin, DateTimeOffset apartir, IEnumerable<Rdv> rdvs, DateTimeOffset maintenant,
        int nombre = NombreProposes, DateOnly? au = null)
    {
        ArgumentNullException.ThrowIfNull(medecin);
        var resultat = new List<Creneau>();
        if (!medecin.Actif || nombre <= 0) return resultat;
        var seuil = apartir > maintenant ? apartir : maintenant;
        var limite = DernierJourReservable(JourClinique.Jour(maintenant));
        var dernier = au is { } a && a < limite ? a : limite;
        var siens = rdvs.Where(r => r.MedecinId == medecin.Id && r.Statut != StatutRdv.Annule).ToList();
        for (var jour = JourClinique.Jour(seuil); jour <= dernier; jour = jour.AddDays(1))
        {
            if (jour.DayOfWeek == DayOfWeek.Sunday) continue;
            foreach (var c in CreneauxDuJour(medecin, jour, siens))
            {
                // Strictement après maintenant (comme « maintenant + 1 ms » du front), et à partir du créneau demandé.
                if (!c.Disponible || c.Debut <= maintenant || c.Debut < apartir) continue;
                resultat.Add(c);
                if (resultat.Count == nombre) return resultat;
            }
        }
        return resultat;
    }

    private static int Minutes(TimeOnly heure) => heure.Hour * 60 + heure.Minute;
}
