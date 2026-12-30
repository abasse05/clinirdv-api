using CliniRdv.Domaine.RendezVous;

namespace CliniRdv.Domaine.Regles;

/// <summary>
/// Libellés des RDV dans le journal d'audit, au caractère près comme les routes BFF (<c>libelleCreneau</c>,
/// <c>formatPlage</c>, <c>STATUT_LIBELLES</c>, <c>MOTIF_ANNULATION_LIBELLES</c>). Heure d'Abidjan (UTC+0).
/// </summary>
public static class FormatRdv
{
    /// <summary>« mar. 8 déc. 10h00 ».</summary>
    public static string LibelleCreneau(DateTimeOffset debut) => $"{FormatMedecin.JourCourt(debut)} {FormatMedecin.HeureRdv(debut)}";

    /// <summary>« 10h30 – 11h00 ».</summary>
    public static string Plage(DateTimeOffset debut, DateTimeOffset fin) => $"{FormatMedecin.HeureRdv(debut)} – {FormatMedecin.HeureRdv(fin)}";

    /// <summary>« mar. 8 déc. 10h30 – 11h00 » (changement « Créneau »).</summary>
    public static string Creneau(DateTimeOffset debut, DateTimeOffset fin) => $"{FormatMedecin.JourCourt(debut)} {Plage(debut, fin)}";

    /// <summary>Entité d'une entrée du journal : « Kouassi Aya · lun. 7 déc. 09h30 » (nom et date du RDV, rien d'autre).</summary>
    public static string LibelleAudit(string nom, string prenoms, DateTimeOffset debut) => $"{nom} {prenoms} · {LibelleCreneau(debut)}";

    /// <summary>Conflit de créneau, sans donnée patient : « mar. 8 déc. 10h00 déjà pris · Dr N’Guessan Paul ».</summary>
    public static string LibelleConflit(DateTimeOffset debut, string nomMedecin, string prenomsMedecin) =>
        $"{LibelleCreneau(debut)} déjà pris · {FormatMedecin.NomMedecin(nomMedecin, prenomsMedecin)}";

    public static string Statut(StatutRdv statut) => statut switch
    {
        StatutRdv.Planifie => "Planifié",
        StatutRdv.Honore => "Honoré",
        StatutRdv.Annule => "Annulé",
        StatutRdv.Absent => "Absent",
        _ => throw new ArgumentOutOfRangeException(nameof(statut), statut, null),
    };

    public static string Motif(MotifAnnulation motif) => motif switch
    {
        MotifAnnulation.DemandePatient => "Demande du patient",
        MotifAnnulation.MedecinIndisponible => "Médecin indisponible",
        MotifAnnulation.PatientHospitalise => "Patient hospitalisé ailleurs",
        MotifAnnulation.ErreurSaisie => "Erreur de saisie",
        MotifAnnulation.Autre => "Autre motif",
        _ => throw new ArgumentOutOfRangeException(nameof(motif), motif, null),
    };

    public static string OuiNon(bool valeur) => valeur ? "Oui" : "Non";
}
