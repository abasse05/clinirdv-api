using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.Regles;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Domaine.Sessions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace CliniRdv.Infrastructure.Persistance;

// Mapping « Fluent API » : le Domaine reste libre de tout attribut EF Core.
// Noms de tables et de colonnes en snake_case (UseSnakeCaseNamingConvention) ; horodatages en timestamptz (UTC).

internal sealed class ConfigurationUtilisateur : IEntityTypeConfiguration<Utilisateur>
{
    public void Configure(EntityTypeBuilder<Utilisateur> b)
    {
        b.ToTable("utilisateurs");
        b.HasKey(u => u.Id);
        b.Property(u => u.NomComplet).HasMaxLength(120);
        b.Property(u => u.Email).HasMaxLength(Email.LongueurMax);
        // L'e-mail est stocké normalisé (minuscules) : un index unique simple suffit à l'unicité sans casse.
        b.HasIndex(u => u.Email).IsUnique();
        b.Property(u => u.EmpreinteMotDePasse).HasMaxLength(512);
        // Fiche médecin rattachée : clé étrangère facultative, index unique (une fiche, au plus un compte ; PostgreSQL
        // accepte plusieurs NULL dans un index unique). Restrict : une fiche n'est jamais supprimée sous un compte.
        b.HasOne<Medecin>().WithMany().HasForeignKey(u => u.MedecinId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(u => u.MedecinId).IsUnique();
        // uint + IsRowVersion → colonne système xmin de PostgreSQL : jeton de concurrence optimiste.
        b.Property(u => u.Version).IsRowVersion();
        // DerniereConnexion vit dans sa propre table (une ligne par compte, même clé), comme type possédé obligatoire :
        // EF la charge avec le compte (jointure automatique) et crée la ligne en même temps que lui. Une connexion
        // n'écrit donc que dans connexions_comptes : le xmin de la ligne utilisateurs (la version du compte) ne bouge pas.
        b.Ignore(u => u.DerniereConnexion);
        b.OwnsOne(u => u.Connexion, c =>
        {
            c.ToTable("connexions_comptes");
            c.WithOwner().HasForeignKey("UtilisateurId");
            c.HasKey("UtilisateurId");
            c.Property<Guid>("UtilisateurId").HasColumnName("utilisateur_id");
            c.Property(x => x.DerniereLe).HasColumnName("derniere_connexion");
        });
        b.Navigation(u => u.Connexion).IsRequired();
    }
}

internal sealed class ConfigurationMedecin : IEntityTypeConfiguration<Medecin>
{
    public void Configure(EntityTypeBuilder<Medecin> b)
    {
        b.ToTable("medecins");
        b.HasKey(m => m.Id);
        b.Property(m => m.Nom).HasMaxLength(ReglesMedecin.NomMax);
        b.Property(m => m.Prenoms).HasMaxLength(ReglesMedecin.PrenomsMax);
        b.Property(m => m.Specialite).HasMaxLength(ReglesMedecin.SpecialiteMax);
        b.Property(m => m.MotifInactivite).HasMaxLength(ReglesMedecin.MotifInactiviteMax);
        // Horaires : collection d'objets valeur (type complexe d'EF Core 10), en jsonb dans la ligne. Une fiche se lit
        // et s'écrit d'un bloc, et toute modification des horaires change le xmin de la ligne (concurrence).
        b.ComplexCollection(m => m.Horaires, c => c.ToJson());
        b.Property(m => m.Version).IsRowVersion();
    }
}

internal sealed class ConfigurationPatient : IEntityTypeConfiguration<Patient>
{
    /// <summary>
    /// Collation ICU non déterministe « fr_base » (déclarée dans <c>CliniRdvDbContext</c>) : ordre français qui ignore
    /// accents et majuscules, comme <c>Intl.Collator("fr", { sensitivity: "base" })</c> côté front.
    /// </summary>
    public const string CollationFrancaise = "fr_base";

    public void Configure(EntityTypeBuilder<Patient> b)
    {
        b.ToTable("patients");
        b.HasKey(p => p.Id);
        // Numéro de dossier : identité « BY DEFAULT » (et non « ALWAYS ») pour que le seed garde les numéros du front
        // (P-00412…) et que la création tire le sien de la séquence avant l'insertion (ServicePatients).
        b.Property(p => p.Numero).UseIdentityByDefaultColumn();
        b.HasIndex(p => p.Numero).IsUnique();
        b.Property(p => p.Nom).HasMaxLength(ReglesPatients.NomMax).UseCollation(CollationFrancaise);
        b.Property(p => p.Prenoms).HasMaxLength(ReglesPatients.PrenomsMax).UseCollation(CollationFrancaise);
        b.Property(p => p.Telephone).HasMaxLength(14);    // « +2250708123456 »
        b.Property(p => p.Adresse).HasMaxLength(ReglesPatients.AdresseMax);
        b.Property(p => p.CreePar).HasMaxLength(120);
        // Formes normalisées, écrites par Patient.Appliquer dans la même écriture que l'édition.
        b.Property(p => p.Recherche).HasMaxLength(ReglesPatients.NomMax + ReglesPatients.PrenomsMax + 2);
        b.Property(p => p.CleIdentite).HasMaxLength(ReglesPatients.NomMax + ReglesPatients.PrenomsMax + 12);
        b.Ignore(p => p.NumeroDossier);
        b.Ignore(p => p.VersionTexte);
        b.Property(p => p.Version).IsRowVersion();

        // Liste triée et paginée : ORDER BY nom, prenoms, numero (collation fr_base) lu dans l'index.
        b.HasIndex(p => new { p.Nom, p.Prenoms, p.Numero });
        // Recherche instantanée : LIKE '%…%' accéléré par des index GIN trigrammes (extension pg_trgm).
        // Index nommés : EF Core n'admet deux index sur la même colonne (téléphone) que s'ils ont chacun un nom dans le
        // modèle ; HasDatabaseName fixe en plus le nom en base (sinon la convention snake_case le recalcule).
        b.HasIndex(p => p.Recherche, "ix_patients_recherche_trgm").HasMethod("gin").HasOperators("gin_trgm_ops")
            .HasDatabaseName("ix_patients_recherche_trgm");
        b.HasIndex(p => p.Telephone, "ix_patients_telephone_trgm").HasMethod("gin").HasOperators("gin_trgm_ops")
            .HasDatabaseName("ix_patients_telephone_trgm");
        // Doublons possibles : égalité sur le téléphone ou sur la clé d'identité (index B-tree ordinaires).
        b.HasIndex(p => p.Telephone, "ix_patients_telephone").HasDatabaseName("ix_patients_telephone");
        b.HasIndex(p => p.CleIdentite);
        // « Nouveaux ce mois-ci ».
        b.HasIndex(p => p.CreeLe);
    }
}

internal sealed class ConfigurationSession : IEntityTypeConfiguration<SessionConnexion>
{
    public void Configure(EntityTypeBuilder<SessionConnexion> b)
    {
        b.ToTable("sessions");
        b.HasKey(s => s.Id);
        b.Property(s => s.AdresseIp).HasMaxLength(45);
        // Un compte n'est jamais supprimé : Restrict empêche toute suppression en cascade accidentelle.
        b.HasOne(s => s.Utilisateur).WithMany().HasForeignKey(s => s.UtilisateurId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => s.UtilisateurId);
        b.HasIndex(s => s.ExpireLe);
    }
}

internal sealed class ConfigurationJetonRafraichissement : IEntityTypeConfiguration<JetonRafraichissement>
{
    public void Configure(EntityTypeBuilder<JetonRafraichissement> b)
    {
        b.ToTable("jetons_rafraichissement");
        b.HasKey(j => j.Id);
        b.Property(j => j.Empreinte).HasMaxLength(32);
        b.HasIndex(j => j.Empreinte).IsUnique();
        b.HasOne(j => j.Session).WithMany(s => s.Jetons).HasForeignKey(j => j.SessionId).OnDelete(DeleteBehavior.Cascade);
        b.Property(j => j.Version).IsRowVersion();
    }
}

internal sealed class ConfigurationTentativesConnexion : IEntityTypeConfiguration<TentativesConnexion>
{
    public void Configure(EntityTypeBuilder<TentativesConnexion> b)
    {
        b.ToTable("tentatives_connexion");
        b.HasKey(t => new { t.AdresseIp, t.Email });
        b.Property(t => t.AdresseIp).HasMaxLength(45);
        b.Property(t => t.Email).HasMaxLength(Email.LongueurMax);
        // Déblocage d'un compte par l'Admin (lot Comptes) : remise à zéro de tous les couples de cet e-mail.
        b.HasIndex(t => t.Email);
    }
}

internal sealed class ConfigurationEntreeAudit : IEntityTypeConfiguration<EntreeAudit>
{
    public void Configure(EntityTypeBuilder<EntreeAudit> b)
    {
        b.ToTable("journal_audit");
        b.HasKey(e => e.Id);
        b.Property(e => e.Numero).UseIdentityAlwaysColumn();
        b.HasIndex(e => e.Numero).IsUnique();
        // Lecture (ServiceAudit) : ORDER BY date DESC, numero DESC, avec ou sans auteur. L'index donne les lignes déjà dans
        // l'ordre : la page se lit sans tri, et le comptage d'un auteur sur une période, sans toucher la table. Pas d'index
        // sur le type : l'écran filtre toujours une période, que le premier index couvre (mesures : docs/apprendre.md § 18.5).
        b.HasIndex(e => new { e.Date, e.Numero }).IsDescending();
        b.HasIndex(e => new { e.UtilisateurId, e.Date, e.Numero }).IsDescending(false, true, true);
        b.Property(e => e.UtilisateurNom).HasMaxLength(Email.LongueurMax);
        b.Property(e => e.Action).HasMaxLength(200);
        b.Property(e => e.EntiteId).HasMaxLength(64);
        b.Property(e => e.EntiteLibelle).HasMaxLength(300);
        b.Property(e => e.Poste).HasMaxLength(100);
        b.Property(e => e.AdresseIp).HasMaxLength(45);
        b.Ignore(e => e.Reference);
        // Listes stockées en jsonb dans la ligne : une entrée du journal se lit toujours d'un bloc.
        b.OwnsMany(e => e.Changements, c => c.ToJson());
        b.OwnsMany(e => e.ChampsInchanges, c => c.ToJson());
    }
}

internal sealed class ConfigurationRdv : IEntityTypeConfiguration<Rdv>
{
    /// <summary>
    /// Contraintes d'exclusion (créées en SQL par la migration <c>Lot4RendezVous</c> : EF Core ne sait pas les modéliser).
    /// Deux RDV non annulés du même médecin, ou du même patient, ne peuvent pas avoir des plages
    /// <c>tstzrange(debut, fin, '[)')</c> qui se chevauchent (<c>&amp;&amp;</c>). Bout à bout, elles ne se chevauchent pas.
    /// </summary>
    public const string ExclusionMedecin = "ex_rendez_vous_medecin_creneau";

    public const string ExclusionPatient = "ex_rendez_vous_patient_creneau";

    public void Configure(EntityTypeBuilder<Rdv> b)
    {
        // tstzrange refuse une borne basse après la borne haute : la contrainte CHECK garde la plage toujours valide.
        b.ToTable("rendez_vous", t => t.HasCheckConstraint("ck_rendez_vous_fin_apres_debut", "fin > debut"));
        b.HasKey(r => r.Id);
        // Identité du patient et du médecin lue par jointure, jamais recopiée (Rdv) ; ni l'un ni l'autre n'est supprimé.
        b.HasOne<Patient>().WithMany().HasForeignKey(r => r.PatientId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Medecin>().WithMany().HasForeignKey(r => r.MedecinId).OnDelete(DeleteBehavior.Restrict);
        b.Property(r => r.Motif).HasMaxLength(ReglesSaisieRdv.MotifMax);
        b.Property(r => r.Precisions).HasMaxLength(ReglesSaisieRdv.PrecisionsMax);
        b.Property(r => r.CommentaireAnnulation).HasMaxLength(ReglesSaisieRdv.CommentaireAnnulationMax);
        b.Property(r => r.CreePar).HasMaxLength(120);
        b.Ignore(r => r.VersionTexte);
        b.Property(r => r.Version).IsRowVersion();

        // Agenda d'un médecin (et occupation de ses créneaux), RDV d'un patient (repères, historique, chevauchement),
        // liste d'une période tous médecins.
        b.HasIndex(r => new { r.MedecinId, r.Debut });
        b.HasIndex(r => new { r.PatientId, r.Debut });
        b.HasIndex(r => r.Debut);
    }
}

internal sealed class ConfigurationChangementStatutRdv : IEntityTypeConfiguration<ChangementStatutRdv>
{
    public void Configure(EntityTypeBuilder<ChangementStatutRdv> b)
    {
        // Une ligne au plus par RDV, hors de la ligne versionnée du RDV (voir ChangementStatutRdv).
        b.ToTable("changements_statut_rdv");
        b.HasKey(c => c.RendezVousId);
        b.HasOne<Rdv>().WithOne().HasForeignKey<ChangementStatutRdv>(c => c.RendezVousId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Utilisateur>().WithMany().HasForeignKey(c => c.AuteurId).OnDelete(DeleteBehavior.Restrict);
        b.Property(c => c.CommentaireAnnulationAvant).HasMaxLength(ReglesSaisieRdv.CommentaireAnnulationMax);
    }
}
