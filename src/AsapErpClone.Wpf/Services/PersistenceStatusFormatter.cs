using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

internal static class PersistenceStatusFormatter
{
    public static string DescribeModuleLocation(ModuleSchema schema) =>
        $"SQL Server table [dbo].[{SqlPersistenceHelpers.ModuleTable(schema)}]";

    public static string DescribeProviderMode()
    {
        var options = DataPersistenceRuntime.Options;
        var database = SqlPersistenceHelpers.ResolveDatabaseName(options.SqlConnectionString);
        return string.IsNullOrWhiteSpace(database)
            ? "SQL Server"
            : $"SQL Server ({database})";
    }
}
