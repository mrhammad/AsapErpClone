using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class DocumentLinesWindow : Window
{
    private readonly string _documentNo;
    private readonly string _mode;
    private readonly DataTable _lineTable = new("DocumentLines");
    private readonly JsonRecordStore _recordStore = new("AsapErpClone");
    private readonly List<ProductCatalogItem> _productCatalog = [];
    private bool _isApplyingRowUpdate;

    public DocumentLinesWindow(string moduleTitle, string documentNo, IReadOnlyList<DocumentLine> existingLines, string mode = "generic")
    {
        InitializeComponent();
        _documentNo = documentNo;
        _mode = mode;
        HeaderText.Text = $"{moduleTitle}: {documentNo}";

        BuildColumns();
        LoadProductCatalog();
        ConfigureGridColumns();
        _lineTable.ColumnChanged += LineTable_OnColumnChanged;
        LoadExistingLines(existingLines);
        LinesGrid.ItemsSource = _lineTable.DefaultView;
    }

    public List<DocumentLine> Lines { get; } = [];

    private void BuildColumns()
    {
        _lineTable.Columns.Add("sku", typeof(string));
        _lineTable.Columns.Add("productName", typeof(string));
        _lineTable.Columns.Add("itemDiscount", typeof(string));
        _lineTable.Columns.Add("gstRate", typeof(string));
        _lineTable.Columns.Add("quantity", typeof(string));
        _lineTable.Columns.Add("unitPrice", typeof(string));
        _lineTable.Columns.Add("unitCost", typeof(string));
        _lineTable.Columns.Add("batchNumber", typeof(string));
        _lineTable.Columns.Add("hsCode", typeof(string));
        _lineTable.Columns.Add("unitName", typeof(string));
        _lineTable.Columns.Add("expiryDate", typeof(string));
        _lineTable.Columns.Add("warehouse", typeof(string));
        _lineTable.Columns.Add("exclTaxAmount", typeof(string));
        _lineTable.Columns.Add("gstAmount", typeof(string));
        _lineTable.Columns.Add("amount", typeof(string));
    }

    private void ConfigureGridColumns()
    {
        LinesGrid.Columns.Clear();

        var productNames = _productCatalog.Select(item => item.Name).ToList();
        var batchOptions = new List<string> { "Auto", "Batch-1", "Batch-2", "Batch-3" };

        LinesGrid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Product",
            SelectedItemBinding = new Binding("[productName]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            ItemsSource = productNames,
            Width = 240
        });

        LinesGrid.Columns.Add(new DataGridComboBoxColumn
        {
            Header = "Batch",
            SelectedItemBinding = new Binding("[batchNumber]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged },
            ItemsSource = batchOptions,
            Width = 110
        });

        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Qty", Binding = new Binding("[quantity]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 90 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Rate", Binding = new Binding("[unitPrice]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 110 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Excl GST", Binding = new Binding("[exclTaxAmount]"), IsReadOnly = true, Width = 120 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "GST %", Binding = new Binding("[gstRate]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 90 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "GST Amt", Binding = new Binding("[gstAmount]"), IsReadOnly = true, Width = 110 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Total", Binding = new Binding("[amount]"), IsReadOnly = true, Width = 120 });

        // Additional detail columns preserved for posting and reconciliation.
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "SKU", Binding = new Binding("[sku]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 130 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Unit Cost", Binding = new Binding("[unitCost]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 95 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Disc.", Binding = new Binding("[itemDiscount]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 75 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "HS Code", Binding = new Binding("[hsCode]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 100 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Unit", Binding = new Binding("[unitName]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 80 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Warehouse", Binding = new Binding("[warehouse]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 150 });
        LinesGrid.Columns.Add(new DataGridTextColumn { Header = "Expiry", Binding = new Binding("[expiryDate]") { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged }, Width = 100 });
    }

    private void LoadProductCatalog()
    {
        try
        {
            var productSchema = new ModuleSchema
            {
                Id = "products-list",
                Title = "Products",
                StorageFile = "products.json",
                Fields =
                [
                    new FieldSchema { Key = "sku", Label = "SKU" },
                    new FieldSchema { Key = "name", Label = "Name" },
                    new FieldSchema { Key = "productName", Label = "Product Name" },
                    new FieldSchema { Key = "unit", Label = "Unit" },
                    new FieldSchema { Key = "unitName", Label = "Unit Name" },
                    new FieldSchema { Key = "hscCode", Label = "HS Code" },
                    new FieldSchema { Key = "hsCode", Label = "HS Code Legacy" },
                    new FieldSchema { Key = "costPrice", Label = "Cost Price" },
                    new FieldSchema { Key = "salePrice", Label = "Sale Price" }
                ]
            };

            var table = _recordStore.Load(productSchema);
            foreach (DataRow row in table.Rows)
            {
                var name = FirstNonEmpty(
                    row["name"]?.ToString(),
                    row["productName"]?.ToString());
                var sku = FirstNonEmpty(row["sku"]?.ToString());
                if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(sku))
                {
                    continue;
                }

                _productCatalog.Add(new ProductCatalogItem
                {
                    Name = string.IsNullOrWhiteSpace(name) ? sku : name,
                    Sku = sku,
                    Unit = FirstNonEmpty(row["unit"]?.ToString(), row["unitName"]?.ToString()),
                    HsCode = FirstNonEmpty(row["hscCode"]?.ToString(), row["hsCode"]?.ToString()),
                    CostPrice = TryParseDecimal(row["costPrice"]?.ToString(), 0),
                    SalePrice = TryParseDecimal(row["salePrice"]?.ToString(), 0)
                });
            }

            var deduped = _productCatalog
                .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            _productCatalog.Clear();
            _productCatalog.AddRange(deduped);
        }
        catch
        {
            // Keep editor usable even when product catalog can't be read.
        }
    }

    private void LoadExistingLines(IReadOnlyList<DocumentLine> existingLines)
    {
        foreach (var line in existingLines.OrderBy(item => item.LineNo))
        {
            var row = _lineTable.NewRow();
            row["sku"] = line.Sku;
            row["productName"] = line.ProductName;
            row["itemDiscount"] = line.ItemDiscount.ToString("0.##", CultureInfo.InvariantCulture);
            row["gstRate"] = line.GstRate.ToString("0.##", CultureInfo.InvariantCulture);
            row["hsCode"] = line.HsCode ?? string.Empty;
            row["unitName"] = line.UnitName ?? string.Empty;
            row["quantity"] = line.Quantity.ToString("0.##", CultureInfo.InvariantCulture);
            row["unitPrice"] = line.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture);
            row["unitCost"] = line.UnitCost.ToString("0.00", CultureInfo.InvariantCulture);
            row["batchNumber"] = line.BatchNumber ?? string.Empty;
            row["expiryDate"] = line.ExpiryDate ?? string.Empty;
            row["warehouse"] = line.Warehouse ?? string.Empty;
            var exclusive = line.Quantity * line.UnitPrice;
            var gstAmount = exclusive * (line.GstRate / 100m);
            row["exclTaxAmount"] = exclusive.ToString("0.00", CultureInfo.InvariantCulture);
            row["gstAmount"] = gstAmount.ToString("0.00", CultureInfo.InvariantCulture);
            row["amount"] = (exclusive + gstAmount - line.ItemDiscount).ToString("0.00", CultureInfo.InvariantCulture);
            _lineTable.Rows.Add(row);
        }
    }

    private void AddLineButton_OnClick(object sender, RoutedEventArgs e)
    {
        var row = _lineTable.NewRow();
        row["sku"] = string.Empty;
        row["productName"] = string.Empty;
        row["itemDiscount"] = "0";
        row["gstRate"] = "0";
        row["quantity"] = "1";
        row["unitPrice"] = "0.00";
        row["unitCost"] = "0.00";
        row["batchNumber"] = "Auto";
        row["hsCode"] = string.Empty;
        row["unitName"] = string.Empty;
        row["expiryDate"] = string.Empty;
        row["warehouse"] = "Main Warehouse";
        row["exclTaxAmount"] = "0.00";
        row["gstAmount"] = "0.00";
        row["amount"] = "0.00";
        _lineTable.Rows.Add(row);
    }

    private void RemoveLineButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (LinesGrid.SelectedItem is not DataRowView selected)
        {
            return;
        }

        _lineTable.Rows.Remove(selected.Row);
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        Lines.Clear();

        var lineNo = 1;
        foreach (DataRow row in _lineTable.Rows)
        {
            var sku = row["sku"]?.ToString()?.Trim() ?? string.Empty;
            var productName = row["productName"]?.ToString()?.Trim() ?? string.Empty;
            var warehouse = row["warehouse"]?.ToString()?.Trim() ?? string.Empty;
            var hsCode = row["hsCode"]?.ToString()?.Trim() ?? string.Empty;
            var unitName = row["unitName"]?.ToString()?.Trim() ?? string.Empty;
            var batchNumber = row["batchNumber"]?.ToString()?.Trim() ?? string.Empty;
            var expiryDate = row["expiryDate"]?.ToString()?.Trim() ?? string.Empty;

            if (string.IsNullOrWhiteSpace(sku) && string.IsNullOrWhiteSpace(productName))
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(sku) && !string.IsNullOrWhiteSpace(productName))
            {
                ApplyProductToRow(row, productName);
                sku = row["sku"]?.ToString()?.Trim() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(sku))
            {
                MessageBox.Show(this, "SKU is required for each line.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(productName))
            {
                productName = sku;
            }

            if (!decimal.TryParse(row["quantity"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0)
            {
                MessageBox.Show(this, $"Quantity must be greater than zero for SKU '{sku}'.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(row["unitPrice"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var unitPrice) || unitPrice < 0)
            {
                MessageBox.Show(this, $"Unit Price is invalid for SKU '{sku}'.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!decimal.TryParse(row["unitCost"]?.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var unitCost) || unitCost < 0)
            {
                MessageBox.Show(this, $"Unit Cost is invalid for SKU '{sku}'.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var conversionFactor = 1m;
            var itemDiscount = TryParseDecimal(row["itemDiscount"]?.ToString(), 0);
            var adtRate = 0m;
            var gstRate = TryParseDecimal(row["gstRate"]?.ToString(), 0);

            if (_mode.Equals("purchase", StringComparison.OrdinalIgnoreCase))
            {
                // On purchase, entered rate is typically cost. Keep price/cost aligned for totals.
                if (unitPrice == 0 && unitCost > 0)
                {
                    unitPrice = unitCost;
                }
            }

            if (_mode.Equals("sales", StringComparison.OrdinalIgnoreCase))
            {
                // On sales, entered rate is selling price; if cost missing, keep it zero unless provided.
                if (unitCost == 0 && unitPrice > 0)
                {
                    unitCost = 0;
                }
            }

            var exclusive = quantity * unitPrice;
            var gstAmount = exclusive * (gstRate / 100m);
            row["exclTaxAmount"] = exclusive.ToString("0.00", CultureInfo.InvariantCulture);
            row["gstAmount"] = gstAmount.ToString("0.00", CultureInfo.InvariantCulture);
            row["amount"] = (exclusive + gstAmount - itemDiscount).ToString("0.00", CultureInfo.InvariantCulture);

            Lines.Add(new DocumentLine
            {
                DocumentNo = _documentNo,
                LineNo = lineNo++,
                Sku = sku,
                ProductName = productName,
                Quantity = quantity,
                UnitPrice = unitPrice,
                UnitCost = unitCost,
                ConversionFactor = conversionFactor,
                ItemDiscount = itemDiscount,
                AdtRate = adtRate,
                HsCode = string.IsNullOrWhiteSpace(hsCode) ? null : hsCode,
                UnitName = string.IsNullOrWhiteSpace(unitName) ? null : unitName,
                BatchNumber = string.IsNullOrWhiteSpace(batchNumber) ? null : batchNumber,
                ExpiryDate = string.IsNullOrWhiteSpace(expiryDate) ? null : expiryDate,
                GstRate = gstRate,
                Warehouse = string.IsNullOrWhiteSpace(warehouse) ? null : warehouse
            });
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static decimal TryParseDecimal(string? text, decimal fallback)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return string.Empty;
    }

    private void LineTable_OnColumnChanged(object? sender, DataColumnChangeEventArgs e)
    {
        if (_isApplyingRowUpdate)
        {
            return;
        }

        var columnName = e.Column.ColumnName;
        if (!columnName.Equals("productName", StringComparison.OrdinalIgnoreCase) &&
            !columnName.Equals("quantity", StringComparison.OrdinalIgnoreCase) &&
            !columnName.Equals("unitPrice", StringComparison.OrdinalIgnoreCase) &&
            !columnName.Equals("gstRate", StringComparison.OrdinalIgnoreCase) &&
            !columnName.Equals("itemDiscount", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _isApplyingRowUpdate = true;
        try
        {
            if (columnName.Equals("productName", StringComparison.OrdinalIgnoreCase))
            {
                ApplyProductToRow(e.Row, e.ProposedValue?.ToString() ?? string.Empty);
            }

            RecalculateRow(e.Row);
        }
        finally
        {
            _isApplyingRowUpdate = false;
        }
    }

    private void ApplyProductToRow(DataRow row, string productName)
    {
        if (string.IsNullOrWhiteSpace(productName))
        {
            return;
        }

        var product = _productCatalog.FirstOrDefault(item =>
            string.Equals(item.Name, productName, StringComparison.OrdinalIgnoreCase));
        if (product is null)
        {
            return;
        }

        row["sku"] = product.Sku;
        row["unitName"] = product.Unit;
        row["hsCode"] = product.HsCode;
        row["unitCost"] = product.CostPrice.ToString("0.00", CultureInfo.InvariantCulture);
        row["unitPrice"] = _mode.Equals("purchase", StringComparison.OrdinalIgnoreCase)
            ? product.CostPrice.ToString("0.00", CultureInfo.InvariantCulture)
            : product.SalePrice.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static void RecalculateRow(DataRow row)
    {
        var qty = TryParseDecimal(row["quantity"]?.ToString(), 0);
        var rate = TryParseDecimal(row["unitPrice"]?.ToString(), 0);
        var gstRate = TryParseDecimal(row["gstRate"]?.ToString(), 0);
        var discount = TryParseDecimal(row["itemDiscount"]?.ToString(), 0);

        var exclusive = qty * rate;
        var gstAmount = exclusive * (gstRate / 100m);
        var total = exclusive + gstAmount - discount;
        if (total < 0)
        {
            total = 0;
        }

        row["exclTaxAmount"] = exclusive.ToString("0.00", CultureInfo.InvariantCulture);
        row["gstAmount"] = gstAmount.ToString("0.00", CultureInfo.InvariantCulture);
        row["amount"] = total.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void LinesGrid_OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (e.Row.Item is not DataRowView rowView)
        {
            return;
        }

        // Ensure totals refresh after the edit is committed.
        Dispatcher.BeginInvoke(new Action(() => RecalculateRow(rowView.Row)));
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; set; } = string.Empty;

        public string Sku { get; set; } = string.Empty;

        public string Unit { get; set; } = string.Empty;

        public string HsCode { get; set; } = string.Empty;

        public decimal CostPrice { get; set; }

        public decimal SalePrice { get; set; }
    }
}
