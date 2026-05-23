using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PosWindow : Window
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentLineStore _lineStore;
    private readonly ErpWorkflowService _workflowService;

    private readonly ObservableCollection<DocumentLine> _cartLines = [];
    private readonly Dictionary<string, ProductCatalogItem> _lookupByBarcode = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ProductCatalogItem> _lookupBySku = new(StringComparer.OrdinalIgnoreCase);

    private string _lastInvoiceNo = string.Empty;
    private string _lastCustomer = string.Empty;
    private DateTime _lastInvoiceDate = DateTime.Today;
    private List<DocumentLine> _lastInvoiceLines = [];
    private decimal _lastSubtotal;
    private decimal _lastTax;
    private decimal _lastDiscount;
    private decimal _lastNetTotal;
    private decimal _lastReceived;
    private decimal _lastChange;
    private bool _isInitializing;

    public PosWindow(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        DocumentLineStore lineStore,
        ErpWorkflowService workflowService)
    {
        InitializeComponent();
        _isInitializing = true;
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _lineStore = lineStore;
        _workflowService = workflowService;

        CartGrid.ItemsSource = _cartLines;
        WarehouseComboBox.SelectedIndex = 0;
        PaymentMethodComboBox.SelectedIndex = 0;
        AutoPostCheckBox.IsChecked = true;
        ReceivedTextBox.Text = "0";

        LoadCustomerOptions();
        LoadProductCatalog();
        _isInitializing = false;
        RecalculateCartTotals();
    }

    private void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        FocusBarcodeInput();
    }

    private void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2)
        {
            FocusBarcodeInput();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F3)
        {
            CustomerComboBox.Focus();
            CustomerComboBox.IsDropDownOpen = true;
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F4)
        {
            ReceivedTextBox.Focus();
            ReceivedTextBox.SelectAll();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Delete)
        {
            RemoveSelectedLine();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.N)
        {
            StartNewCart();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Shift && e.Key == Key.F8)
        {
            CheckoutAndOptionallyPrint(printAfterCheckout: true);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F8)
        {
            CheckoutAndOptionallyPrint(printAfterCheckout: false);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F9)
        {
            PrintLastInvoice();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void BarcodeTextBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Tab))
        {
            return;
        }

        var scanText = BarcodeTextBox.Text.Trim();
        BarcodeTextBox.Clear();
        if (TryAddScannedProduct(scanText))
        {
            StatusTextBlock.Text = $"Added '{scanText}' to cart.";
        }
        else
        {
            StatusTextBlock.Text = $"Barcode/SKU '{scanText}' not found.";
        }

        FocusBarcodeInput();
        e.Handled = true;
    }

    private bool TryAddScannedProduct(string scanText)
    {
        if (string.IsNullOrWhiteSpace(scanText))
        {
            return false;
        }

        if (!_lookupByBarcode.TryGetValue(scanText, out var product) &&
            !_lookupBySku.TryGetValue(scanText, out product))
        {
            return false;
        }

        AddProductToCart(product);
        return true;
    }

    private void AddProductToCart(ProductCatalogItem product)
    {
        var existing = FindExistingCartLine(product);
        if (existing is not null)
        {
            existing.Quantity += 1;
        }
        else
        {
            _cartLines.Add(new DocumentLine
            {
                DocumentNo = string.Empty,
                LineNo = _cartLines.Count + 1,
                Sku = product.Sku,
                ProductName = product.Name,
                Quantity = 1,
                UnitPrice = product.SalePrice > 0 ? product.SalePrice : product.CostPrice,
                UnitCost = product.CostPrice,
                GstRate = product.TaxRate,
                UnitName = product.Unit,
                Warehouse = ResolveWarehouse()
            });
        }

        NormalizeLineNumbers();
        DataGridRefreshHelper.RefreshItems(CartGrid, _cartLines);
        RecalculateCartTotals();
    }

    private DocumentLine? FindExistingCartLine(ProductCatalogItem product)
    {
        if (!string.IsNullOrWhiteSpace(product.Sku))
        {
            var bySku = _cartLines.FirstOrDefault(line =>
                line.Sku.Equals(product.Sku, StringComparison.OrdinalIgnoreCase));
            if (bySku is not null)
            {
                return bySku;
            }
        }

        return _cartLines.FirstOrDefault(line =>
            line.ProductName.Equals(product.Name, StringComparison.OrdinalIgnoreCase));
    }

    private void CartGrid_OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeLineNumbers();
            DataGridRefreshHelper.RefreshItems(CartGrid, _cartLines);
            RecalculateCartTotals();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void CartGrid_OnCurrentCellChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeLineNumbers();
            DataGridRefreshHelper.ScheduleRefresh(CartGrid, _cartLines, Dispatcher);
            RecalculateCartTotals();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void TotalsInput_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RecalculateCartTotals();
    }

    private void RemoveSelectedButton_OnClick(object sender, RoutedEventArgs e)
    {
        RemoveSelectedLine();
    }

    private void CheckoutButton_OnClick(object sender, RoutedEventArgs e)
    {
        CheckoutAndOptionallyPrint(printAfterCheckout: false);
    }

    private void CheckoutAndPrintButton_OnClick(object sender, RoutedEventArgs e)
    {
        CheckoutAndOptionallyPrint(printAfterCheckout: true);
    }

    private void PrintLastButton_OnClick(object sender, RoutedEventArgs e)
    {
        PrintLastInvoice();
    }

    private void NewCartButton_OnClick(object sender, RoutedEventArgs e)
    {
        StartNewCart();
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void CheckoutAndOptionallyPrint(bool printAfterCheckout)
    {
        if (_cartLines.Count == 0)
        {
            MessageBox.Show(this, "Cart is empty. Scan products first.", "POS", MessageBoxButton.OK, MessageBoxImage.Information);
            FocusBarcodeInput();
            return;
        }

        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var invoiceNo = GenerateNextDocumentNumber(salesTable, "invoiceNo", "INV");
        var invoiceDate = DateTime.Now;
        var customer = ResolveCustomerName();
        var warehouse = ResolveWarehouse();
        var paymentMethod = ResolvePaymentMethod();
        var discount = ReadDecimal(DiscountTextBox?.Text);

        NormalizeLineNumbers(invoiceNo, warehouse);
        var totals = CalculateTotals();
        var received = ReadDecimal(ReceivedTextBox?.Text);
        if (received <= 0)
        {
            received = totals.Total;
        }

        var recordedPayment = received > totals.Total ? totals.Total : received;
        var paymentStatus = recordedPayment >= totals.Total
            ? "Paid"
            : recordedPayment > 0
                ? "Partial"
                : "Unpaid";

        var row = salesTable.NewRow();
        foreach (var field in salesSchema.Fields)
        {
            row[field.Key] = string.Empty;
        }

        row["invoiceNo"] = invoiceNo;
        row["invoiceDate"] = invoiceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        row["customer"] = customer;
        row["warehouse"] = warehouse;
        row["subtotal"] = totals.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        row["taxAmount"] = totals.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture);
        row["taxPercent"] = totals.TaxPercent.ToString("0.##", CultureInfo.InvariantCulture);
        row["discount"] = discount.ToString("0.00", CultureInfo.InvariantCulture);
        row["shippingCharges"] = "0.00";
        row["invoiceTotal"] = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
        row["costAmount"] = totals.CostTotal.ToString("0.00", CultureInfo.InvariantCulture);
        row["quantity"] = totals.TotalQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        row["lineItemsCount"] = _cartLines.Count.ToString(CultureInfo.InvariantCulture);
        row["addPayment"] = "true";
        row["paymentAmount"] = recordedPayment.ToString("0.00", CultureInfo.InvariantCulture);
        row["paymentMethod"] = paymentMethod;
        row["paymentAccount"] = "POS";
        row["paymentReferenceNo"] = invoiceNo;
        row["paymentDate"] = invoiceDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        row["paymentStatus"] = paymentStatus;
        SetIfColumnExists(row, "status", "Draft");
        row["postingStatus"] = "Draft";
        row["salesRep"] = "POS Terminal";
        SetIfColumnExists(row, "notes", "Created via POS terminal");
        row["sku"] = _cartLines[0].Sku;
        row["productName"] = _cartLines[0].ProductName;
        row["unitPrice"] = _cartLines[0].UnitPrice.ToString("0.00", CultureInfo.InvariantCulture);

        salesTable.Rows.Add(row);
        _lineStore.Save("sales-lines.json", invoiceNo, _cartLines.ToList());

        string finalStatusMessage;
        if (AutoPostCheckBox.IsChecked == true)
        {
            try
            {
                var result = _workflowService.Post(salesSchema, salesTable, row);
                finalStatusMessage = $"{invoiceNo} saved and posted. {result.Summary}";
            }
            catch (Exception ex)
            {
                _recordStore.Save(salesSchema, salesTable);
                finalStatusMessage = $"{invoiceNo} saved as Draft. Auto-post failed: {ex.Message}";
            }
        }
        else
        {
            _recordStore.Save(salesSchema, salesTable);
            finalStatusMessage = $"{invoiceNo} saved successfully.";
        }

        _lastInvoiceNo = invoiceNo;
        _lastCustomer = customer;
        _lastInvoiceDate = invoiceDate;
        _lastInvoiceLines = _cartLines.Select(CloneLine).ToList();
        _lastSubtotal = totals.Subtotal;
        _lastTax = totals.TaxAmount;
        _lastDiscount = discount;
        _lastNetTotal = totals.Total;
        _lastReceived = received;
        _lastChange = received - totals.Total;

        StatusTextBlock.Text = finalStatusMessage;
        if (printAfterCheckout)
        {
            PrintLastInvoice();
        }

        StartNewCart();
    }

    private void PrintLastInvoice()
    {
        if (string.IsNullOrWhiteSpace(_lastInvoiceNo) || _lastInvoiceLines.Count == 0)
        {
            MessageBox.Show(this, "No completed POS bill found to print.", "POS Print", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var printDialog = new PrintDialog();
        if (printDialog.ShowDialog() != true)
        {
            return;
        }

        var document = BuildReceiptDocument();
        printDialog.PrintDocument(((IDocumentPaginatorSource)document).DocumentPaginator, $"POS Receipt {_lastInvoiceNo}");
        StatusTextBlock.Text = $"Printed bill {_lastInvoiceNo}.";
    }

    private FlowDocument BuildReceiptDocument()
    {
        var document = new FlowDocument
        {
            PagePadding = new Thickness(30),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12
        };

        document.Blocks.Add(new Paragraph(new Bold(new Run("ASAP ERP - POS RECEIPT"))));
        document.Blocks.Add(new Paragraph(new Run($"Invoice: {_lastInvoiceNo}")));
        document.Blocks.Add(new Paragraph(new Run($"Date: {_lastInvoiceDate:yyyy-MM-dd HH:mm:ss}")));
        document.Blocks.Add(new Paragraph(new Run($"Customer: {_lastCustomer}")));
        document.Blocks.Add(new Paragraph(new Run(new string('-', 48))));

        foreach (var line in _lastInvoiceLines)
        {
            var baseAmount = line.Quantity * line.UnitPrice;
            var lineTotal = baseAmount + (baseAmount * (line.GstRate / 100m));
            document.Blocks.Add(new Paragraph(new Run(
                $"{line.ProductName}{Environment.NewLine}" +
                $"  {line.Quantity:0.##} x {line.UnitPrice:0.00}  Tax {line.GstRate:0.##}%  = {lineTotal:0.00}")));
        }

        document.Blocks.Add(new Paragraph(new Run(new string('-', 48))));
        document.Blocks.Add(new Paragraph(new Run($"Subtotal : {_lastSubtotal:0.00}")));
        document.Blocks.Add(new Paragraph(new Run($"Tax      : {_lastTax:0.00}")));
        document.Blocks.Add(new Paragraph(new Run($"Discount : {_lastDiscount:0.00}")));
        document.Blocks.Add(new Paragraph(new Bold(new Run($"Net Total: {_lastNetTotal:0.00}"))));
        document.Blocks.Add(new Paragraph(new Run($"Received : {_lastReceived:0.00}")));
        document.Blocks.Add(new Paragraph(new Run($"Change   : {_lastChange:0.00}")));
        document.Blocks.Add(new Paragraph(new Run(new string('-', 48))));
        document.Blocks.Add(new Paragraph(new Run("Thank you for your purchase.")));
        return document;
    }

    private void RemoveSelectedLine()
    {
        if (CartGrid.SelectedItem is not DocumentLine selected)
        {
            return;
        }

        _cartLines.Remove(selected);
        NormalizeLineNumbers();
        DataGridRefreshHelper.RefreshItems(CartGrid, _cartLines);
        RecalculateCartTotals();
    }

    private void StartNewCart()
    {
        _cartLines.Clear();
        if (DiscountTextBox is not null)
        {
            DiscountTextBox.Text = "0";
        }

        if (ReceivedTextBox is not null)
        {
            ReceivedTextBox.Text = "0";
        }
        StatusTextBlock.Text = "New cart started. Scan barcode to add products.";
        RecalculateCartTotals();
        FocusBarcodeInput();
    }

    private void NormalizeLineNumbers(string? documentNo = null, string? warehouse = null)
    {
        var resolvedDocumentNo = documentNo ?? string.Empty;
        var resolvedWarehouse = string.IsNullOrWhiteSpace(warehouse) ? ResolveWarehouse() : warehouse;
        for (var index = 0; index < _cartLines.Count; index++)
        {
            var line = _cartLines[index];
            line.LineNo = index + 1;
            line.DocumentNo = resolvedDocumentNo;
            line.Warehouse = resolvedWarehouse;
            if (line.Quantity <= 0)
            {
                line.Quantity = 1;
            }
        }
    }

    private DocumentTotals CalculateTotals()
    {
        var subtotal = _cartLines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = _cartLines.Sum(line =>
        {
            var baseAmount = line.Quantity * line.UnitPrice;
            return baseAmount * (line.GstRate / 100m);
        });
        var discount = ReadDecimal(DiscountTextBox?.Text);
        if (discount < 0)
        {
            discount = 0;
        }

        var total = subtotal + tax - discount;
        if (total < 0)
        {
            total = 0;
        }

        var costTotal = _cartLines.Sum(line => line.Quantity * line.UnitCost);
        var totalQuantity = _cartLines.Sum(line => line.Quantity);
        var taxPercent = subtotal > 0 ? (tax / subtotal) * 100m : 0m;
        return new DocumentTotals
        {
            Subtotal = subtotal,
            TaxAmount = tax,
            TaxPercent = taxPercent,
            Discount = discount,
            Total = total,
            CostTotal = costTotal,
            TotalQuantity = totalQuantity
        };
    }

    private void RecalculateCartTotals()
    {
        if (_isInitializing ||
            SubtotalTextBlock is null ||
            TaxTextBlock is null ||
            NetTotalTextBlock is null ||
            ChangeTextBlock is null)
        {
            return;
        }

        var totals = CalculateTotals();
        var received = ReadDecimal(ReceivedTextBox?.Text);
        var change = received - totals.Total;

        SubtotalTextBlock.Text = totals.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        TaxTextBlock.Text = totals.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture);
        NetTotalTextBlock.Text = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
        ChangeTextBlock.Text = change.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void FocusBarcodeInput()
    {
        BarcodeTextBox.Focus();
        BarcodeTextBox.SelectAll();
    }

    private void LoadCustomerOptions()
    {
        try
        {
            var contactsSchema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
            var contactsTable = _recordStore.Load(contactsSchema);
            var customers = contactsTable.Rows.Cast<DataRow>()
                .Where(row => ReadRowText(row, "contactType").Contains("customer", StringComparison.OrdinalIgnoreCase))
                .Select(row => ReadRowText(row, "contactName"))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!customers.Contains("Walk-in Customer", StringComparer.OrdinalIgnoreCase))
            {
                customers.Insert(0, "Walk-in Customer");
            }

            CustomerComboBox.ItemsSource = customers;
            CustomerComboBox.Text = customers.FirstOrDefault() ?? "Walk-in Customer";
        }
        catch
        {
            CustomerComboBox.ItemsSource = null;
            CustomerComboBox.Text = "Walk-in Customer";
        }
    }

    private void LoadProductCatalog()
    {
        _lookupByBarcode.Clear();
        _lookupBySku.Clear();

        var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
        var productsTable = _recordStore.Load(productsSchema);
        foreach (DataRow row in productsTable.Rows)
        {
            var product = new ProductCatalogItem
            {
                Name = ReadRowText(row, "name"),
                Sku = ReadRowText(row, "sku"),
                Barcode = ReadRowText(row, "barcode"),
                Unit = ReadRowText(row, "unit", "Pcs"),
                CostPrice = ReadDecimal(row, "costPrice"),
                SalePrice = ReadDecimal(row, "salePrice"),
                TaxRate = ResolveProductTaxRate(row)
            };

            if (string.IsNullOrWhiteSpace(product.Sku) && string.IsNullOrWhiteSpace(product.Barcode))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(product.Barcode) && !_lookupByBarcode.ContainsKey(product.Barcode))
            {
                _lookupByBarcode[product.Barcode] = product;
            }

            if (!string.IsNullOrWhiteSpace(product.Sku) && !_lookupBySku.ContainsKey(product.Sku))
            {
                _lookupBySku[product.Sku] = product;
            }
        }
    }

    private static decimal ResolveProductTaxRate(DataRow row)
    {
        var manualRate = ReadDecimal(row, "manualTaxRate");
        if (manualRate > 0)
        {
            return manualRate;
        }

        var taxStructure = ReadRowText(row, "taxStructure");
        if (taxStructure.Contains("15", StringComparison.OrdinalIgnoreCase))
        {
            return 15m;
        }

        if (taxStructure.Contains("10", StringComparison.OrdinalIgnoreCase))
        {
            return 10m;
        }

        if (taxStructure.Contains("5", StringComparison.OrdinalIgnoreCase))
        {
            return 5m;
        }

        return 0m;
    }

    private static string GenerateNextDocumentNumber(DataTable table, string column, string prefix)
    {
        var max = 0;
        if (!table.Columns.Contains(column))
        {
            return $"{prefix}-{DateTime.Today:yyyy}-{1:0000}";
        }

        foreach (DataRow row in table.Rows)
        {
            var raw = row[column]?.ToString() ?? string.Empty;
            var digits = new string(raw.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (int.TryParse(digits, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                max = Math.Max(max, value);
            }
        }

        return $"{prefix}-{DateTime.Today:yyyy}-{(max + 1):0000}";
    }

    private string ResolveWarehouse()
    {
        var warehouse = (WarehouseComboBox.Text ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(warehouse) ? "Main Warehouse" : warehouse;
    }

    private string ResolveCustomerName()
    {
        var customer = (CustomerComboBox.Text ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(customer) ? "Walk-in Customer" : customer;
    }

    private string ResolvePaymentMethod()
    {
        var paymentMethod = (PaymentMethodComboBox.Text ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(paymentMethod) ? "Cash" : paymentMethod;
    }

    private static string ReadRowText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static decimal ReadDecimal(DataRow row, string column)
    {
        return ReadDecimal(ReadRowText(row, column));
    }

    private static decimal ReadDecimal(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : 0m;
    }

    private static void SetIfColumnExists(DataRow row, string column, string value)
    {
        if (row.Table.Columns.Contains(column))
        {
            row[column] = value;
        }
    }

    private static DocumentLine CloneLine(DocumentLine source)
    {
        return new DocumentLine
        {
            DocumentNo = source.DocumentNo,
            LineNo = source.LineNo,
            Sku = source.Sku,
            ProductName = source.ProductName,
            Quantity = source.Quantity,
            UnitPrice = source.UnitPrice,
            UnitCost = source.UnitCost,
            GstRate = source.GstRate,
            UnitName = source.UnitName,
            Warehouse = source.Warehouse,
            HsCode = source.HsCode,
            BatchNumber = source.BatchNumber,
            ExpiryDate = source.ExpiryDate
        };
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; init; } = string.Empty;
        public string Sku { get; init; } = string.Empty;
        public string Barcode { get; init; } = string.Empty;
        public string Unit { get; init; } = "Pcs";
        public decimal CostPrice { get; init; }
        public decimal SalePrice { get; init; }
        public decimal TaxRate { get; init; }
    }
}
