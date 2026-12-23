using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Regles;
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
        b.HasIndex(e => e.Date).IsDescending();
        b.HasIndex(e => e.UtilisateurId);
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
