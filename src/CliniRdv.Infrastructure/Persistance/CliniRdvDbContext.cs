using CliniRdv.Domaine.Audit;
using CliniRdv.Domaine.Comptes;
using CliniRdv.Domaine.Medecins;
using CliniRdv.Domaine.Patients;
using CliniRdv.Domaine.RendezVous;
using CliniRdv.Domaine.Sessions;
using Microsoft.EntityFrameworkCore;

namespace CliniRdv.Infrastructure.Persistance;

/// <summary>
/// Unité de travail EF Core sur PostgreSQL. Une instance par requête HTTP (durée de vie « scoped ») :
/// elle suit les entités chargées et écrit tous les changements en une transaction à <c>SaveChangesAsync</c>.
/// Le mapping de chaque entité est dans <c>Configurations.cs</c>.
/// </summary>
public sealed class CliniRdvDbContext(DbContextOptions<CliniRdvDbContext> options) : DbContext(options)
{
    public DbSet<Utilisateur> Utilisateurs => Set<Utilisateur>();
    public DbSet<Medecin> Medecins => Set<Medecin>();
    public DbSet<Patient> Patients => Set<Patient>();
    public DbSet<Rdv> RendezVous => Set<Rdv>();
    public DbSet<ChangementStatutRdv> ChangementsStatutRdv => Set<ChangementStatutRdv>();
    public DbSet<SessionConnexion> Sessions => Set<SessionConnexion>();
    public DbSet<JetonRafraichissement> JetonsRafraichissement => Set<JetonRafraichissement>();
    public DbSet<TentativesConnexion> TentativesConnexion => Set<TentativesConnexion>();
    public DbSet<EntreeAudit> JournalAudit => Set<EntreeAudit>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Recherche des patients : index trigrammes (LIKE '%…%'). Extension « de confiance » depuis PostgreSQL 13 :
        // le propriétaire de la base peut la créer sans être superutilisateur.
        modelBuilder.HasPostgresExtension("pg_trgm");
        // Anti double réservation : la contrainte d'exclusion des RDV compare un uuid avec « = » dans un index GiST,
        // ce que GiST ne sait faire qu'avec btree_gist (extension « de confiance », comme pg_trgm).
        modelBuilder.HasPostgresExtension("btree_gist");
        // Ordre alphabétique français sans accent ni casse (ICU, niveau 1) : non déterministe, donc « Kouassi » = « kouassi ».
        modelBuilder.HasCollation(ConfigurationPatient.CollationFrancaise, locale: "fr-u-ks-level1", provider: "icu", deterministic: false);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CliniRdvDbContext).Assembly);
    }

    /// <summary>Conventions globales : toutes les énumérations sont stockées en texte lisible (« Secretaire »), pas en entier.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Role>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<TypeAudit>().HaveConversion<string>().HaveMaxLength(30);
        configurationBuilder.Properties<TypeEntite>().HaveConversion<string>().HaveMaxLength(30);
        configurationBuilder.Properties<Sexe>().HaveConversion<string>().HaveMaxLength(10);
        configurationBuilder.Properties<StatutRdv>().HaveConversion<string>().HaveMaxLength(20);
        configurationBuilder.Properties<MotifAnnulation>().HaveConversion<string>().HaveMaxLength(30);
    }
}
