using System.Data;
using System.Globalization;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Services;

public sealed class ProductPackProfile
{
    public decimal PiecesPerBox { get; init; }

    public decimal BoxesPerCarton { get; init; }

    public decimal CartonFactor =>
        PiecesPerBox > 0 && BoxesPerCarton > 0 ? PiecesPerBox * BoxesPerCarton : 0m;

    public static ProductPackProfile Empty { get; } = new();
}

public sealed class ProductUnitConversionService
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private List<UnitDefinition>? _units;

    public ProductUnitConversionService(JsonRecordStore recordStore, ModuleSchemaCatalog schemaCatalog)
    {
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
    }

    public IReadOnlyList<string> GetSelectableUnitNames(string? preferredUnit = null)
    {
        var units = LoadUnits()
            .Where(unit => unit.IsActive)
            .OrderByDescending(unit => unit.ConversionFactor)
            .ThenBy(unit => unit.Name, StringComparer.OrdinalIgnoreCase)
            .Select(unit => unit.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (!string.IsNullOrWhiteSpace(preferredUnit) &&
            !units.Any(name => name.Equals(preferredUnit.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            units.Insert(0, preferredUnit.Trim());
        }

        if (units.Count == 0)
        {
            return ["Pcs", "Unit", "Box", "Carton"];
        }

        return units;
    }

    public decimal ResolveConversionFactor(string? unitName, ProductPackProfile? pack = null, string? productBaseUnit = null)
    {
        if (string.IsNullOrWhiteSpace(unitName))
        {
            return 1m;
        }

        var trimmed = unitName.Trim();
        if (IsBaseUnitName(trimmed, productBaseUnit))
        {
            return 1m;
        }

        if (UnitMatches(trimmed, "box") && pack is { PiecesPerBox: > 0 })
        {
            return pack.PiecesPerBox;
        }

        if (UnitMatches(trimmed, "carton", "ctn") && pack is { CartonFactor: > 0 })
        {
            return pack.CartonFactor;
        }

        var unit = FindUnit(trimmed);
        return unit?.ConversionFactor ?? 1m;
    }

    public ProductPackProfile ResolvePackProfile(DataRow? productRow)
    {
        if (productRow is null)
        {
            return ProductPackProfile.Empty;
        }

        return new ProductPackProfile
        {
            PiecesPerBox = ReadDecimal(productRow, "piecesPerBox"),
            BoxesPerCarton = ReadDecimal(productRow, "boxesPerCarton")
        };
    }

    public ProductPackProfile ResolvePackProfile(decimal piecesPerBox, decimal boxesPerCarton) =>
        piecesPerBox > 0 || boxesPerCarton > 0
            ? new ProductPackProfile { PiecesPerBox = piecesPerBox, BoxesPerCarton = boxesPerCarton }
            : ProductPackProfile.Empty;

    public decimal ResolveConversionFactor(string? unitName)
        => ResolveConversionFactor(unitName, null);

    public string ResolveDefaultUnitName(string? preferredUnit = null)
    {
        if (!string.IsNullOrWhiteSpace(preferredUnit))
        {
            var match = FindUnit(preferredUnit);
            if (match is not null)
            {
                return match.Name;
            }

            return preferredUnit.Trim();
        }

        var baseUnit = LoadUnits().FirstOrDefault(unit => unit.IsActive && unit.IsBaseUnit);
        return baseUnit?.Name ?? "Pcs";
    }

    public decimal ConvertPriceBetweenUnits(
        decimal priceInSourceUnit,
        string? sourceUnitName,
        string? targetUnitName,
        ProductPackProfile? pack = null,
        string? productBaseUnit = null)
    {
        var sourceFactor = ResolveConversionFactor(sourceUnitName, pack, productBaseUnit);
        var targetFactor = ResolveConversionFactor(targetUnitName, pack, productBaseUnit);
        if (sourceFactor <= 0)
        {
            sourceFactor = 1m;
        }

        if (targetFactor <= 0)
        {
            targetFactor = 1m;
        }

        return priceInSourceUnit * (targetFactor / sourceFactor);
    }

    public UnitQuantityBreakdown ResolveQuantityBreakdown(DocumentLine line) =>
        ResolveQuantityBreakdown(line.Quantity, line.UnitName, line.ConversionFactor);

    public UnitQuantityBreakdown ResolveQuantityBreakdown(
        decimal saleQuantity,
        string? unitName,
        decimal conversionFactor)
    {
        var factor = conversionFactor > 0 ? conversionFactor : ResolveConversionFactor(unitName);
        var baseUnits = saleQuantity * factor;
        var normalizedUnit = string.IsNullOrWhiteSpace(unitName) ? string.Empty : unitName.Trim();
        var units = LoadUnits().Where(unit => unit.IsActive).ToList();

        decimal cartons = 0m;
        decimal boxes = 0m;
        var cartonUnit = FindPreferredUnit(units, "carton", "ctn");
        var boxUnit = FindPreferredUnit(units, "box");

        if (!string.IsNullOrWhiteSpace(normalizedUnit) &&
            cartonUnit is not null &&
            normalizedUnit.Equals(cartonUnit.Name, StringComparison.OrdinalIgnoreCase))
        {
            cartons = saleQuantity;
        }
        else if (cartonUnit is not null && cartonUnit.ConversionFactor > 0)
        {
            cartons = Math.Floor(baseUnits / cartonUnit.ConversionFactor);
        }

        if (!string.IsNullOrWhiteSpace(normalizedUnit) &&
            boxUnit is not null &&
            normalizedUnit.Equals(boxUnit.Name, StringComparison.OrdinalIgnoreCase))
        {
            boxes = saleQuantity;
        }
        else if (boxUnit is not null && boxUnit.ConversionFactor > 0)
        {
            boxes = Math.Floor(baseUnits / boxUnit.ConversionFactor);
        }

        return new UnitQuantityBreakdown
        {
            SaleQuantity = saleQuantity,
            BaseUnits = baseUnits,
            Cartons = cartons,
            Boxes = boxes,
            UnitName = normalizedUnit,
            ConversionFactor = factor
        };
    }

    public void ApplyUnitToLine(
        DocumentLine line,
        string? unitName,
        decimal? productSalePrice = null,
        string? productDefaultUnit = null,
        ProductPackProfile? pack = null)
    {
        if (string.IsNullOrWhiteSpace(unitName))
        {
            return;
        }

        var resolvedUnit = ResolveDefaultUnitName(unitName);
        var previousUnit = line.UnitName;
        var productBaseUnit = productDefaultUnit;
        var previousFactor = line.ConversionFactor > 0
            ? line.ConversionFactor
            : ResolveConversionFactor(previousUnit, pack, productBaseUnit);
        var nextFactor = ResolveConversionFactor(resolvedUnit, pack, productBaseUnit);

        if (line.UnitPrice > 0 &&
            !string.IsNullOrWhiteSpace(previousUnit) &&
            previousFactor > 0 &&
            nextFactor > 0 &&
            !resolvedUnit.Equals(previousUnit, StringComparison.OrdinalIgnoreCase))
        {
            line.UnitPrice = ConvertPriceBetweenUnits(line.UnitPrice, previousUnit, resolvedUnit, pack, productBaseUnit);
        }
        else if (line.UnitPrice <= 0 && productSalePrice is > 0)
        {
            var defaultUnit = ResolveDefaultUnitName(productDefaultUnit);
            line.UnitPrice = ConvertPriceBetweenUnits(productSalePrice.Value, defaultUnit, resolvedUnit, pack, productBaseUnit);
        }

        line.UnitName = resolvedUnit;
        line.ConversionFactor = nextFactor;
    }

    private bool IsBaseUnitName(string unitName, string? productBaseUnit = null)
    {
        if (!string.IsNullOrWhiteSpace(productBaseUnit) &&
            unitName.Equals(productBaseUnit.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var unit = FindUnit(unitName);
        if (unit?.IsBaseUnit == true)
        {
            return true;
        }

        return UnitMatches(unitName, "piece", "pieces", "pcs", "pc", "unit");
    }

    private static bool UnitMatches(string unitName, params string[] keywords) =>
        !string.IsNullOrWhiteSpace(unitName) &&
        keywords.Any(keyword => unitName.Contains(keyword, StringComparison.OrdinalIgnoreCase));

    private UnitDefinition? FindPreferredUnit(IReadOnlyList<UnitDefinition> units, params string[] keywords)
    {
        return units
            .OrderByDescending(unit => unit.ConversionFactor)
            .FirstOrDefault(unit =>
                keywords.Any(keyword =>
                    unit.Name.Contains(keyword, StringComparison.OrdinalIgnoreCase) ||
                    unit.ShortName.Contains(keyword, StringComparison.OrdinalIgnoreCase)));
    }

    private UnitDefinition? FindUnit(string unitName)
    {
        var trimmed = unitName.Trim();
        return LoadUnits().FirstOrDefault(unit =>
            unit.Name.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
            unit.ShortName.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
    }

    private List<UnitDefinition> LoadUnits()
    {
        if (_units is not null)
        {
            return _units;
        }

        var schema = _schemaCatalog.GetSchemaOrDefault("product-units", "Units");
        var table = _recordStore.Load(schema);
        var units = new List<UnitDefinition>();

        foreach (DataRow row in table.Rows)
        {
            var name = ReadText(row, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                name = ReadText(row, "shortName");
            }

            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            var isBaseUnit = ReadBool(row, "isBaseUnit");
            var conversionFactor = isBaseUnit ? 1m : ReadDecimal(row, "conversionFactor", 1m);
            if (conversionFactor <= 0)
            {
                conversionFactor = 1m;
            }

            units.Add(new UnitDefinition
            {
                Name = name,
                ShortName = ReadText(row, "shortName"),
                BaseUnitName = ReadText(row, "baseUnit"),
                ConversionFactor = conversionFactor,
                IsBaseUnit = isBaseUnit,
                IsActive = ReadText(row, "status", "Active").Equals("Active", StringComparison.OrdinalIgnoreCase)
            });
        }

        if (units.Count == 0)
        {
            units.Add(new UnitDefinition { Name = "Pcs", ShortName = "Pcs", ConversionFactor = 1m, IsBaseUnit = true, IsActive = true });
            units.Add(new UnitDefinition { Name = "Box", ShortName = "Box", BaseUnitName = "Pcs", ConversionFactor = 1m, IsActive = true });
            units.Add(new UnitDefinition { Name = "Carton", ShortName = "CTN", BaseUnitName = "Pcs", ConversionFactor = 1m, IsActive = true });
        }

        _units = units;
        return _units;
    }

    private static string ReadText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static bool ReadBool(DataRow row, string column)
    {
        var text = ReadText(row, column);
        return text.Equals("true", StringComparison.OrdinalIgnoreCase) ||
               text.Equals("yes", StringComparison.OrdinalIgnoreCase) ||
               text == "1";
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback = 0m)
    {
        var text = ReadText(row, column);
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        return decimal.TryParse(text.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private sealed class UnitDefinition
    {
        public string Name { get; init; } = string.Empty;

        public string ShortName { get; init; } = string.Empty;

        public string BaseUnitName { get; init; } = string.Empty;

        public decimal ConversionFactor { get; init; } = 1m;

        public bool IsBaseUnit { get; init; }

        public bool IsActive { get; init; } = true;
    }
}

public sealed class UnitQuantityBreakdown
{
    public decimal SaleQuantity { get; init; }

    public decimal BaseUnits { get; init; }

    public decimal Cartons { get; init; }

    public decimal Boxes { get; init; }

    public string UnitName { get; init; } = string.Empty;

    public decimal ConversionFactor { get; init; } = 1m;
}

public static class DocumentLineQuantityHelper
{
    public static decimal GetBaseQuantity(DocumentLine line)
    {
        if (line is null)
        {
            return 0m;
        }

        var factor = line.ConversionFactor > 0 ? line.ConversionFactor : 1m;
        return line.Quantity * factor;
    }

    public static UnitQuantityBreakdown GetDisplayBreakdown(DocumentLine line)
    {
        var factor = line.ConversionFactor > 0 ? line.ConversionFactor : 1m;
        var baseUnits = line.Quantity * factor;
        var unitName = line.UnitName?.Trim() ?? string.Empty;
        var isCarton = UnitMatches(unitName, "carton", "ctn");
        var isBox = UnitMatches(unitName, "box");

        return new UnitQuantityBreakdown
        {
            SaleQuantity = line.Quantity,
            BaseUnits = baseUnits,
            Cartons = isCarton ? line.Quantity : 0m,
            Boxes = isBox ? line.Quantity : 0m,
            UnitName = unitName,
            ConversionFactor = factor
        };
    }

    private static bool UnitMatches(string unitName, params string[] keywords) =>
        !string.IsNullOrWhiteSpace(unitName) &&
        keywords.Any(keyword => unitName.Contains(keyword, StringComparison.OrdinalIgnoreCase));
}
