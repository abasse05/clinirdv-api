using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CliniRdv.Infrastructure.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class ConnexionsComptesSeparees : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "connexions_comptes",
                columns: table => new
                {
                    utilisateur_id = table.Column<Guid>(type: "uuid", nullable: false),
                    derniere_connexion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_connexions_comptes", x => x.utilisateur_id);
                    table.ForeignKey(
                        name: "fk_connexions_comptes_utilisateurs_id",
                        column: x => x.utilisateur_id,
                        principalTable: "utilisateurs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Une ligne par compte existant (le type possédé est obligatoire), avec sa dernière connexion, avant de
            // supprimer l'ancienne colonne : aucune donnée perdue.
            migrationBuilder.Sql(
                "INSERT INTO connexions_comptes (utilisateur_id, derniere_connexion) SELECT id, derniere_connexion FROM utilisateurs;");

            migrationBuilder.DropColumn(
                name: "derniere_connexion",
                table: "utilisateurs");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "derniere_connexion",
                table: "utilisateurs",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.Sql(
                "UPDATE utilisateurs u SET derniere_connexion = c.derniere_connexion FROM connexions_comptes c WHERE c.utilisateur_id = u.id;");

            migrationBuilder.DropTable(
                name: "connexions_comptes");
        }
    }
}
