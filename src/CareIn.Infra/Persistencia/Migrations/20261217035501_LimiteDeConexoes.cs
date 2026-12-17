using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class LimiteDeConexoes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "limite_conexoes",
                table: "clinicas",
                type: "integer",
                nullable: false,
                defaultValue: 5);

            migrationBuilder.AddCheckConstraint(
                name: "ck_clinicas_limite_conexoes",
                table: "clinicas",
                sql: "limite_conexoes between 1 and 50");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_clinicas_limite_conexoes",
                table: "clinicas");

            migrationBuilder.DropColumn(
                name: "limite_conexoes",
                table: "clinicas");
        }
    }
}
