using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CliniRdv.Infrastructure.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class Initiale : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "journal_audit",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    numero = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    date = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    utilisateur_id = table.Column<Guid>(type: "uuid", nullable: true),
                    utilisateur_nom = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    utilisateur_role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    action = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    entite_type = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    entite_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    entite_libelle = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    poste = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    adresse_ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    champs_inchanges = table.Column<string>(type: "jsonb", nullable: true),
                    changements = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_journal_audit", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "tentatives_connexion",
                columns: table => new
                {
                    adresse_ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    nombre_echecs = table.Column<int>(type: "integer", nullable: false),
                    premier_echec = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    bloque_jusqua = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tentatives_connexion", x => new { x.adresse_ip, x.email });
                });

            migrationBuilder.CreateTable(
                name: "utilisateurs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    nom_complet = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    role = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    actif = table.Column<bool>(type: "boolean", nullable: false),
                    desactive_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    derniere_connexion = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    empreinte_mot_de_passe = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    doit_changer_mot_de_passe = table.Column<bool>(type: "boolean", nullable: false),
                    temporaire_expire_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    generation_session = table.Column<int>(type: "integer", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    cree_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_utilisateurs", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    utilisateur_id = table.Column<Guid>(type: "uuid", nullable: false),
                    ouverte_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expire_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    generation = table.Column<int>(type: "integer", nullable: false),
                    revoquee_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    adresse_ip = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_sessions_utilisateurs_utilisateur_id",
                        column: x => x.utilisateur_id,
                        principalTable: "utilisateurs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "jetons_rafraichissement",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    empreinte = table.Column<byte[]>(type: "bytea", maxLength: 32, nullable: false),
                    cree_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expire_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    utilise_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    revoque_le = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_jetons_rafraichissement", x => x.id);
                    table.ForeignKey(
                        name: "fk_jetons_rafraichissement_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_jetons_rafraichissement_empreinte",
                table: "jetons_rafraichissement",
                column: "empreinte",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_jetons_rafraichissement_session_id",
                table: "jetons_rafraichissement",
                column: "session_id");

            migrationBuilder.CreateIndex(
                name: "ix_journal_audit_date",
                table: "journal_audit",
                column: "date",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_journal_audit_numero",
                table: "journal_audit",
                column: "numero",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_journal_audit_utilisateur_id",
                table: "journal_audit",
                column: "utilisateur_id");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_expire_le",
                table: "sessions",
                column: "expire_le");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_utilisateur_id",
                table: "sessions",
                column: "utilisateur_id");

            migrationBuilder.CreateIndex(
                name: "ix_tentatives_connexion_email",
                table: "tentatives_connexion",
                column: "email");

            migrationBuilder.CreateIndex(
                name: "ix_utilisateurs_email",
                table: "utilisateurs",
                column: "email",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "jetons_rafraichissement");

            migrationBuilder.DropTable(
                name: "journal_audit");

            migrationBuilder.DropTable(
                name: "tentatives_connexion");

            migrationBuilder.DropTable(
                name: "sessions");

            migrationBuilder.DropTable(
                name: "utilisateurs");
        }
    }
}
