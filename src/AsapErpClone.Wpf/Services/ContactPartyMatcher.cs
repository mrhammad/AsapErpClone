using System.Data;

namespace AsapErpClone.Wpf.Services;

internal static class ContactPartyMatcher
{
    public static string ResolveDisplayName(DataRow row) => ResolveGridName(row);

    /// <summary>
    /// Primary label for the contacts grid NAME column.
    /// </summary>
    public static string ResolveGridName(DataRow row)
    {
        var personName = ResolvePersonName(row);
        if (!string.IsNullOrWhiteSpace(personName))
        {
            return personName;
        }

        var contactName = ReadText(row, "contactName");
        if (!string.IsNullOrWhiteSpace(contactName))
        {
            return contactName;
        }

        return ReadText(row, "businessName");
    }

    /// <summary>
    /// BUSINESS column — only when it differs from the grid name.
    /// </summary>
    public static string ResolveGridBusinessName(DataRow row)
    {
        var businessName = ReadText(row, "businessName");
        if (string.IsNullOrWhiteSpace(businessName))
        {
            return string.Empty;
        }

        var gridName = ResolveGridName(row);
        return gridName.Equals(businessName, StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : businessName;
    }

    /// <summary>
    /// Preferred label on purchase/sales documents: business name when available.
    /// </summary>
    public static string ResolveBusinessDisplayName(DataRow row)
    {
        var businessName = ReadText(row, "businessName");
        if (!string.IsNullOrWhiteSpace(businessName))
        {
            return businessName;
        }

        return ResolveGridName(row);
    }

    /// <summary>
    /// Maps a stored party label (person or business) to the contact business display name.
    /// </summary>
    public static string ResolveBusinessDisplayName(DataTable contactsTable, string partyOnDocument)
    {
        if (string.IsNullOrWhiteSpace(partyOnDocument) || contactsTable.Rows.Count == 0)
        {
            return partyOnDocument?.Trim() ?? string.Empty;
        }

        foreach (DataRow row in contactsTable.Rows)
        {
            if (MatchesContact(row, partyOnDocument))
            {
                return ResolveBusinessDisplayName(row);
            }
        }

        return partyOnDocument.Trim();
    }

    /// <summary>
    /// First + last name only (no company fallback).
    /// </summary>
    public static string ResolvePersonName(DataRow row)
    {
        var firstName = ReadText(row, "firstName");
        var lastName = ReadText(row, "lastName");
        return $"{firstName} {lastName}".Trim();
    }

    public static string ResolveLedgerName(IDictionary<string, string> contactValues)
    {
        var contactName = ReadValue(contactValues, "contactName");
        if (!string.IsNullOrWhiteSpace(contactName))
        {
            return contactName;
        }

        var businessName = ReadValue(contactValues, "businessName");
        if (!string.IsNullOrWhiteSpace(businessName))
        {
            return businessName;
        }

        var firstName = ReadValue(contactValues, "firstName");
        var lastName = ReadValue(contactValues, "lastName");
        return $"{firstName} {lastName}".Trim();
    }

    public static bool MatchesContact(IDictionary<string, string> contactValues, string partyOnDocument)
    {
        if (string.IsNullOrWhiteSpace(partyOnDocument))
        {
            return false;
        }

        foreach (var alias in GetAliases(contactValues))
        {
            if (alias.Equals(partyOnDocument.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool MatchesContact(DataRow contactRow, string partyOnDocument)
    {
        var aliases = GetAliases(contactRow);
        if (string.IsNullOrWhiteSpace(partyOnDocument))
        {
            return false;
        }

        return aliases.Any(alias => alias.Equals(partyOnDocument.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static IEnumerable<string> GetAliases(IDictionary<string, string> contactValues)
    {
        return GetAliases(
            ReadValue(contactValues, "contactName"),
            ReadValue(contactValues, "businessName"),
            ReadValue(contactValues, "firstName"),
            ReadValue(contactValues, "lastName"),
            ReadValue(contactValues, "contactCode"));
    }

    public static IEnumerable<string> GetAliases(DataRow contactRow)
    {
        return GetAliases(
            ReadText(contactRow, "contactName"),
            ReadText(contactRow, "businessName"),
            ReadText(contactRow, "firstName"),
            ReadText(contactRow, "lastName"),
            ReadText(contactRow, "contactCode"));
    }

    private static IEnumerable<string> GetAliases(
        string contactName,
        string businessName,
        string firstName,
        string lastName,
        string contactCode)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in new[]
                 {
                     contactName,
                     businessName,
                     $"{firstName} {lastName}".Trim(),
                     contactCode
                 })
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (seen.Add(candidate.Trim()))
            {
                yield return candidate.Trim();
            }
        }
    }

    private static string ReadValue(IDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : string.Empty;

    public static HashSet<string> ResolveMatchingAliases(DataTable contactsTable, string partyName)
    {
        if (string.IsNullOrWhiteSpace(partyName))
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        foreach (DataRow row in contactsTable.Rows)
        {
            var aliases = GetAliases(row).ToList();
            if (aliases.Any(alias => alias.Equals(partyName.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                return aliases.ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }

        return new HashSet<string>([partyName.Trim()], StringComparer.OrdinalIgnoreCase);
    }

    private static string ReadText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }
}
