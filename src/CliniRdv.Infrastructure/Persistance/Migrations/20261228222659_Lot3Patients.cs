using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CliniRdv.Infrastructure.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class Lot3Patients : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:CollationDefinition:fr_base", "fr-u-ks-level1,fr-u-ks-level1,icu,False")
                .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

            migrationBuilder.CreateTable(
                name: "patients",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    nom = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false, collation: "fr_base"),
                    prenoms = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false, collation: "fr_base"),
                    sexe = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    date_naissance = table.Column<DateOnly>(type: "date", nullable: false),
                    telephone = table.Column<string>(type: "character varying(14)", maxLength: 14, nullable: false),
                    adresse = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    cree_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    cree_par = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    recherche = table.Column<string>(type: "character varying(202)", maxLength: 202, nullable: false),
                    cle_identite = table.Column<string>(type: "character varying(212)", maxLength: 212, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_patients", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_patients_cle_identite",
                table: "patients",
                column: "cle_identite");

            migrationBuilder.CreateIndex(
                name: "ix_patients_cree_le",
                table: "patients",
                column: "cree_le");

            migrationBuilder.CreateIndex(
                name: "ix_patients_nom_prenoms_numero",
                table: "patients",
                columns: new[] { "nom", "prenoms", "numero" });

            migrationBuilder.CreateIndex(
                name: "ix_patients_numero",
                table: "patients",
                column: "numero",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_patients_recherche_trgm",
                table: "patients",
                column: "recherche")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_patients_telephone",
                table: "patients",
                column: "telephone");

            migrationBuilder.CreateIndex(
                name: "ix_patients_telephone_trgm",
                table: "patients",
                column: "telephone")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "patients");

            migrationBuilder.AlterDatabase()
                .OldAnnotation("Npgsql:CollationDefinition:fr_base", "fr-u-ks-level1,fr-u-ks-level1,icu,False")
                .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
        }
    }
}
