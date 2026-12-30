using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CliniRdv.Infrastructure.Persistance.Migrations
{
    /// <inheritdoc />
    public partial class Lot5JournalAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_journal_audit_date",
                table: "journal_audit");

            migrationBuilder.DropIndex(
                name: "ix_journal_audit_utilisateur_id",
                table: "journal_audit");

            migrationBuilder.CreateIndex(
                name: "ix_journal_audit_date_numero",
                table: "journal_audit",
                columns: new[] { "date", "numero" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_journal_audit_utilisateur_id_date_numero",
                table: "journal_audit",
                columns: new[] { "utilisateur_id", "date", "numero" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_journal_audit_date_numero",
                table: "journal_audit");

            migrationBuilder.DropIndex(
                name: "ix_journal_audit_utilisateur_id_date_numero",
                table: "journal_audit");

            migrationBuilder.CreateIndex(
                name: "ix_journal_audit_date",
                table: "journal_audit",
                column: "date",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "ix_journal_audit_utilisateur_id",
                table: "journal_audit",
                column: "utilisateur_id");
        }
    }
}
