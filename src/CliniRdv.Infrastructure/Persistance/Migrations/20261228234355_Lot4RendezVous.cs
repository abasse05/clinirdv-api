using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CliniRdv.Infrastructure.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class Lot4RendezVous : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:CollationDefinition:fr_base", "fr-u-ks-level1,fr-u-ks-level1,icu,False")
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,")
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .OldAnnotation("Npgsql:CollationDefinition:fr_base", "fr-u-ks-level1,fr-u-ks-level1,icu,False")
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "rendez_vous",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_id = table.Column<Guid>(type: "uuid", nullable: false),
                    medecin_id = table.Column<Guid>(type: "uuid", nullable: false),
                    debut = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    fin = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    motif = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    precisions = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    statut = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motif_annulation = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    commentaire_annulation = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    prevenir_patient = table.Column<bool>(type: "boolean", nullable: true),
                    rappel_sms = table.Column<bool>(type: "boolean", nullable: false),
                    cree_par = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    cree_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    arrive_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_rendez_vous", x => x.id);
                    table.CheckConstraint("ck_rendez_vous_fin_apres_debut", "fin > debut");
                    table.ForeignKey(
                        name: "fk_rendez_vous_medecins_medecin_id",
                        column: x => x.medecin_id,
                        principalTable: "medecins",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_rendez_vous_patients_patient_id",
                        column: x => x.patient_id,
                        principalTable: "patients",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "changements_statut_rdv",
                columns: table => new
                {
                    rendez_vous_id = table.Column<Guid>(type: "uuid", nullable: false),
                    auteur_id = table.Column<Guid>(type: "uuid", nullable: false),
                    fait_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    statut_avant = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    motif_annulation_avant = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    commentaire_annulation_avant = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    version_apres = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_changements_statut_rdv", x => x.rendez_vous_id);
                    table.ForeignKey(
                        name: "fk_changements_statut_rdv_rendez_vous_rendez_vous_id",
                        column: x => x.rendez_vous_id,
                        principalTable: "rendez_vous",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_changements_statut_rdv_utilisateurs_auteur_id",
                        column: x => x.auteur_id,
                        principalTable: "utilisateurs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_changements_statut_rdv_auteur_id",
                table: "changements_statut_rdv",
                column: "auteur_id");

            migrationBuilder.CreateIndex(
                name: "ix_rendez_vous_debut",
                table: "rendez_vous",
                column: "debut");

            migrationBuilder.CreateIndex(
                name: "ix_rendez_vous_medecin_id_debut",
                table: "rendez_vous",
                columns: new[] { "medecin_id", "debut" });

            migrationBuilder.CreateIndex(
                name: "ix_rendez_vous_patient_id_debut",
                table: "rendez_vous",
                columns: new[] { "patient_id", "debut" });

            // Écrit à la main (EF Core ne modélise pas les contraintes d'exclusion) : anti double réservation garanti par
            // la base. Deux RDV non annulés du même médecin, ou du même patient, ne peuvent pas avoir des plages
            // [debut, fin[ qui se chevauchent (&&). btree_gist permet l'égalité (=) sur un uuid dans l'index GiST.
            // Noms repris par ConfigurationRdv.ExclusionMedecin / ExclusionPatient (traduction du 23P01 en 409).
            migrationBuilder.Sql("""
                ALTER TABLE rendez_vous ADD CONSTRAINT ex_rendez_vous_medecin_creneau
                    EXCLUDE USING gist (medecin_id WITH =, tstzrange(debut, fin, '[)') WITH &&)
                    WHERE (statut <> 'Annule');
                """);
            migrationBuilder.Sql("""
                ALTER TABLE rendez_vous ADD CONSTRAINT ex_rendez_vous_patient_creneau
                    EXCLUDE USING gist (patient_id WITH =, tstzrange(debut, fin, '[)') WITH &&)
                    WHERE (statut <> 'Annule');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE rendez_vous DROP CONSTRAINT IF EXISTS ex_rendez_vous_patient_creneau;");
            migrationBuilder.Sql("ALTER TABLE rendez_vous DROP CONSTRAINT IF EXISTS ex_rendez_vous_medecin_creneau;");

            migrationBuilder.DropTable(
                name: "changements_statut_rdv");

            migrationBuilder.DropTable(
                name: "rendez_vous");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:CollationDefinition:fr_base", "fr-u-ks-level1,fr-u-ks-level1,icu,False")
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,")
                .OldAnnotation("Npgsql:CollationDefinition:fr_base", "fr-u-ks-level1,fr-u-ks-level1,icu,False")
                .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,")
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
        }
    }
}
