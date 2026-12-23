using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CliniRdv.Infrastructure.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class Lot2MedecinsComptes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "medecin_id",
                table: "utilisateurs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "medecins",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    nom = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    prenoms = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    specialite = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    duree_creneau = table.Column<int>(type: "integer", nullable: false),
                    actif = table.Column<bool>(type: "boolean", nullable: false),
                    motif_inactivite = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    date_retour = table.Column<DateOnly>(type: "date", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    cree_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    horaires = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_medecins", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "ix_utilisateurs_medecin_id",
                table: "utilisateurs",
                column: "medecin_id",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_utilisateurs_medecins_medecin_id",
                table: "utilisateurs",
                column: "medecin_id",
                principalTable: "medecins",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_utilisateurs_medecins_medecin_id",
                table: "utilisateurs");

            migrationBuilder.DropTable(
                name: "medecins");

            migrationBuilder.DropIndex(
                name: "ix_utilisateurs_medecin_id",
                table: "utilisateurs");

            migrationBuilder.DropColumn(
                name: "medecin_id",
                table: "utilisateurs");
        }
    }
}
