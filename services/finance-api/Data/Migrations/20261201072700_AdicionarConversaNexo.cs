using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Financas.Data.Migrations;

public partial class AdicionarConversaNexo : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "conversas_nexo",
            columns: table => new
            {
                UsuarioId = table.Column<Guid>(type: "char(36)", nullable: false),
                Revisao = table.Column<Guid>(type: "char(36)", nullable: false),
                Historico = table.Column<string>(type: "longtext", nullable: false)
                    .Annotation("MySql:CharSet", "utf8mb4")
            },
            constraints: table => table.PrimaryKey("PK_conversas_nexo", conversa => conversa.UsuarioId))
            .Annotation("MySql:CharSet", "utf8mb4");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("conversas_nexo");
    }
}
