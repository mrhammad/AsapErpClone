using System.Text;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class SqlMigrationScriptBuilder
{
    public string BuildCreateTableScript(ModuleSchema schema, string? explicitTableName = null)
    {
        var tableName = string.IsNullOrWhiteSpace(explicitTableName)
            ? ToSqlName(schema.Id)
            : explicitTableName;

        var sql = new StringBuilder();
        sql.AppendLine($"IF OBJECT_ID(N'[dbo].[{tableName}]', N'U') IS NULL");
        sql.AppendLine("BEGIN");
        sql.AppendLine($"    CREATE TABLE [dbo].[{tableName}] (");
        var columnLines = new List<string>
        {
            "        [Id] INT IDENTITY(1,1) NOT NULL PRIMARY KEY"
        };

        foreach (var field in schema.Fields)
        {
            columnLines.Add(
                $"        [{ToSqlName(field.Key)}] {MapToSqlType(field.Type)} {(field.Required ? "NOT NULL" : "NULL")}");
        }

        columnLines.Add("        [CreatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()");
        columnLines.Add("        [UpdatedAt] DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()");

        for (var index = 0; index < columnLines.Count; index++)
        {
            var comma = index == columnLines.Count - 1 ? string.Empty : ",";
            sql.AppendLine($"{columnLines[index]}{comma}");
        }

        sql.AppendLine("    );");
        sql.AppendLine("END");

        return sql.ToString();
    }

    private static string ToSqlName(string value)
    {
        var safe = value.Replace("-", "_", StringComparison.Ordinal)
            .Replace(" ", "_", StringComparison.Ordinal);
        return safe;
    }

    private static string MapToSqlType(string fieldType)
    {
        return fieldType.ToLowerInvariant() switch
        {
            "number" => "DECIMAL(18,2)",
            "currency" => "DECIMAL(18,2)",
            "date" => "DATE",
            "datetime" => "DATETIME2",
            "bool" => "BIT",
            "textarea" => "NVARCHAR(MAX)",
            "enum" => "NVARCHAR(128)",
            _ => "NVARCHAR(255)"
        };
    }
}
