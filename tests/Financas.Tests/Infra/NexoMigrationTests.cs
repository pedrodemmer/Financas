using Financas.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Financas.Tests.Infra;

public class NexoMigrationTests
{
    [Fact]
    public void Migracao_do_historico_corresponde_ao_modelo_MySql()
    {
        using var db = new FinancasDbContextDesignTimeFactory().CreateDbContext([]);
        db.Database.HasPendingModelChanges().Should().BeFalse();

        var sql = db.GetService<IMigrator>().GenerateScript(
            fromMigration: "20261112093000_AdicionarPlanejamentoFinanceiro",
            toMigration: "20261201072700_AdicionarConversaNexo");

        sql.Should().Contain("CREATE TABLE `conversas_nexo`")
            .And.Contain("PRIMARY KEY").And.Contain("utf8mb4");
    }
}
