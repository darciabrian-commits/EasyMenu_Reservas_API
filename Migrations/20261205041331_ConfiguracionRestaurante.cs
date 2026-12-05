using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace EasyMenu.Reservas.API.Migrations
{
    /// <inheritdoc />
    public partial class ConfiguracionRestaurante : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ConfiguracionRestaurante",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    HorariosSemanalesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    HorariosEspecialesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    DuracionReservaMinutos = table.Column<int>(type: "int", nullable: false),
                    DuracionMaximaSesionConsumoMinutos = table.Column<int>(type: "int", nullable: false),
                    VigenciaCodigoTemporalMinutos = table.Column<int>(type: "int", nullable: false),
                    ToleranciaLlegadaTardiaMinutos = table.Column<int>(type: "int", nullable: false),
                    ZonaHorariaId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ReservasPublicasHabilitadas = table.Column<bool>(type: "bit", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConfiguracionRestaurante", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "ConfiguracionRestaurante",
                columns:
                [
                    "Id",
                    "HorariosSemanalesJson",
                    "HorariosEspecialesJson",
                    "DuracionReservaMinutos",
                    "DuracionMaximaSesionConsumoMinutos",
                    "VigenciaCodigoTemporalMinutos",
                    "ToleranciaLlegadaTardiaMinutos",
                    "ZonaHorariaId",
                    "ReservasPublicasHabilitadas"
                ],
                values:
                [
                    1,
                    "{\"Sunday\":[{\"apertura\":\"10:00\",\"cierre\":\"21:00\"}],\"Monday\":[{\"apertura\":\"10:00\",\"cierre\":\"21:00\"}],\"Tuesday\":[{\"apertura\":\"10:00\",\"cierre\":\"21:00\"}],\"Wednesday\":[{\"apertura\":\"10:00\",\"cierre\":\"21:00\"}],\"Thursday\":[{\"apertura\":\"10:00\",\"cierre\":\"21:00\"}],\"Friday\":[{\"apertura\":\"10:00\",\"cierre\":\"21:00\"}],\"Saturday\":[{\"apertura\":\"10:00\",\"cierre\":\"21:00\"}]}",
                    "{}",
                    90,
                    120,
                    5,
                    15,
                    "America/El_Salvador",
                    false
                ]);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ConfiguracionRestaurante");
        }
    }
}
