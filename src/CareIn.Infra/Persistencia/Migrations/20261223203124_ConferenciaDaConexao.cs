using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareIn.Infra.Persistencia.Migrations
{
    /// <inheritdoc />
    public partial class ConferenciaDaConexao : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "conferido_em",
                table: "conexoes",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "problema_conferencia",
                table: "conexoes",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "conferido_em",
                table: "conexoes");

            migrationBuilder.DropColumn(
                name: "problema_conferencia",
                table: "conexoes");
        }
    }
}
