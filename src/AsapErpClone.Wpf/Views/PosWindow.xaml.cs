using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Printing;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PosWindow : Window
{
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly DocumentLineStore _lineStore;
    private readonly ErpWorkflowService _workflowService;
    private readonly DocumentPaymentStore _paymentStore;
    private readonly PosHeldSaleStore _heldSaleStore;
    private readonly SalesStockAvailabilityService _stockAvailability;
    private readonly TaxScheduleService _taxScheduleService;

    private readonly ObservableCollection<DocumentLine> _cartLines = [];
    private readonly Dictionary<string, ProductCatalogItem> _lookupByBarcode = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ProductCatalogItem> _lookupBySku = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ProductCatalogItem> _lookupByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PosProductTile> _catalogProducts = [];
    private readonly Dictionary<string, decimal> _stockBySku = new(StringComparer.OrdinalIgnoreCase);

    private readonly decimal _openingCashInHand;
    private DispatcherTimer? _clockTimer;
    private string _productFilterMode = "Category";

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
    private decimal _lastShipping;
    private string _lastPaymentMethod = string.Empty;
    private string _lastWarehouse = string.Empty;
    private bool _isInitializing;

    public PosWindow(
        JsonRecordStore recordStore,
        ModuleSchemaCatalog schemaCatalog,
        DocumentLineStore lineStore,
        ErpWorkflowService workflowService,
        decimal openingCashInHand = 0)
    {
        // RadioButton.Checked can fire during InitializeComponent before later named controls exist.
        _isInitializing = true;
        InitializeComponent();
        _recordStore = recordStore;
        _schemaCatalog = schemaCatalog;
        _lineStore = lineStore;
        _workflowService = workflowService;
        _paymentStore = new DocumentPaymentStore("AsapErpClone");
        _heldSaleStore = new PosHeldSaleStore("AsapErpClone");
        _stockAvailability = new SalesStockAvailabilityService(recordStore, schemaCatalog);
        _taxScheduleService = new TaxScheduleService(recordStore, schemaCatalog);
        _openingCashInHand = openingCashInHand;

        CartGrid.ItemsSource = _cartLines;
        LoadWarehouseOptions();
        AutoPostCheckBox.IsChecked = true;
        OpeningCashTextBlock.Text = $"Cash in hand: {openingCashInHand:0.00}";

        LoadCustomerOptions();
        LoadSalesPersonOptions();
        LoadStockLevels();
        LoadProductCatalog();
        RefreshProductFilterOptions();
        BindProductTiles();
        StartClock();

        _isInitializing = false;
        ShortcutsLegendTextBlock.Text = PosShortcutDefinitions.BuildLegendText();
        RecalculateCartTotals();
    }

    private void Window_OnLoaded(object sender, RoutedEventArgs e)
    {
        FocusProductSearch();
    }

    protected override void OnClosed(EventArgs e)
    {
        _clockTimer?.Stop();
        base.OnClosed(e);
    }

    private void StartClock()
    {
        void UpdateClock() => ClockTextBlock.Text = DateTime.Now.ToString("MM/dd/yyyy HH:mm", CultureInfo.InvariantCulture);

        UpdateClock();
        _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _clockTimer.Tick += (_, _) => UpdateClock();
        _clockTimer.Start();
    }

    private void Window_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (PosShortcutDefinitions.Search.Matches(e))
        {
            FocusProductSearch();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.Customer.Matches(e))
        {
            FocusCustomerSelection();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.Hold.Matches(e))
        {
            PerformHoldAction();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.Discount.Matches(e))
        {
            FocusDiscountField();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.MultiplePay.Matches(e))
        {
            BeginMultipleCheckout();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.SalesPerson.Matches(e))
        {
            FocusSalesPersonSelection();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.Pay.Matches(e))
        {
            BeginPayCheckout();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.Reprint.Matches(e))
        {
            PrintLastInvoice(promptForPrinter: true);
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.RemoveLine.Matches(e) && CanRemoveSelectedLineViaShortcut())
        {
            RemoveSelectedLine();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.NewCart.Matches(e))
        {
            StartNewCart();
            e.Handled = true;
            return;
        }

        if (PosShortcutDefinitions.Close.Matches(e))
        {
            Close();
            e.Handled = true;
        }
    }

    private void FocusCustomerSelection()
    {
        CustomerComboBox.Focus();
        CustomerComboBox.IsDropDownOpen = true;
    }

    private void FocusSalesPersonSelection()
    {
        SalesPersonComboBox.Focus();
        SalesPersonComboBox.IsDropDownOpen = true;
    }

    private void FocusDiscountField()
    {
        DiscountTextBox.Focus();
        DiscountTextBox.SelectAll();
    }

    private void PerformHoldAction()
    {
        if (_cartLines.Count > 0)
        {
            SaveCurrentCartAsHold();
            return;
        }

        ShowHeldSalesPicker(replaceCurrentCart: false);
    }

    private bool CanRemoveSelectedLineViaShortcut()
    {
        if (CartGrid.SelectedItem is null)
        {
            return false;
        }

        if (Keyboard.FocusedElement is not DependencyObject focused)
        {
            return true;
        }

        if (ReferenceEquals(focused, DiscountTextBox) || ReferenceEquals(focused, ShippingTextBox))
        {
            return false;
        }

        if (focused is TextBox textBox &&
            ReferenceEquals(textBox, ProductSearchTextBox) &&
            !string.IsNullOrEmpty(textBox.Text))
        {
            return false;
        }

        if (focused is TextBox && IsWithinCartGrid(focused))
        {
            return false;
        }

        return true;
    }

    private static bool IsWithinCartGrid(DependencyObject element)
    {
        while (element is not null)
        {
            if (element is DataGrid { Name: "CartGrid" })
            {
                return true;
            }

            element = VisualTreeHelper.GetParent(element);
        }

        return false;
    }

    private void ProductSearchTextBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Tab))
        {
            return;
        }

        var searchText = ProductSearchTextBox.Text.Trim();
        ProductSearchTextBox.Clear();
        if (TryAddScannedProduct(searchText))
        {
            StatusTextBlock.Text = $"Added '{searchText}' to cart.";
        }
        else
        {
            StatusTextBlock.Text = $"Product '{searchText}' not found.";
        }

        FocusProductSearch();
        e.Handled = true;
    }

    private void FocusProductSearchButton_OnClick(object sender, RoutedEventArgs e) =>
        FocusProductSearch();

    private bool TryAddScannedProduct(string searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText))
        {
            return false;
        }

        if (!_lookupByBarcode.TryGetValue(searchText, out var product) &&
            !_lookupBySku.TryGetValue(searchText, out product) &&
            !_lookupByName.TryGetValue(searchText, out product))
        {
            var match = _catalogProducts.FirstOrDefault(tile =>
                tile.Name.Contains(searchText, StringComparison.OrdinalIgnoreCase));
            product = match?.Product;
        }

        if (product is null)
        {
            return false;
        }

        AddProductToCart(product);
        return true;
    }

    private void ProductTileButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: PosProductTile tile })
        {
            AddProductToCart(tile.Product);
            StatusTextBlock.Text = $"Added {tile.Name} to cart.";
        }
    }

    private void RemoveCartLineButton_OnClick(object sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.DataContext is DocumentLine line)
        {
            _cartLines.Remove(line);
            NormalizeLineNumbers();
            DataGridRefreshHelper.RefreshItems(CartGrid, _cartLines);
            RecalculateCartTotals();
        }
    }

    private void ProductFilterRadio_OnChecked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        _productFilterMode = CategoryFilterRadio.IsChecked == true
            ? "Category"
            : BrandFilterRadio.IsChecked == true
                ? "Brand"
                : "All";
        RefreshProductFilterOptions();
        BindProductTiles();
    }

    private void ProductFilterComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        BindProductTiles();
    }

    private void HoldButton_OnClick(object sender, RoutedEventArgs e) => PerformHoldAction();

    private void MultipleButton_OnClick(object sender, RoutedEventArgs e) => BeginMultipleCheckout();

    private void PayButton_OnClick(object sender, RoutedEventArgs e) => BeginPayCheckout();

    private void BeginMultipleCheckout()
    {
        if (!TryGetTotalPayable(out var total))
        {
            return;
        }

        var paymentWindow = new PosMultiplePaymentWindow(total) { Owner = this };
        if (ModelessDialogRunner.Show(paymentWindow) != true)
        {
            return;
        }

        CheckoutAndCompleteSale(
            paymentMethod: "Multiple",
            amountReceived: total,
            paymentDetailNote: paymentWindow.PaymentSummary);
    }

    private void BeginPayCheckout()
    {
        if (!TryGetTotalPayable(out var total))
        {
            return;
        }

        var paymentWindow = new PosPayAllWindow(total) { Owner = this };
        if (ModelessDialogRunner.Show(paymentWindow) != true)
        {
            return;
        }

        if (paymentWindow.SelectedPaymentMethod.Equals("Cash", StringComparison.OrdinalIgnoreCase))
        {
            CompleteCashCheckout(total);
            return;
        }

        CheckoutAndCompleteSale(
            paymentMethod: paymentWindow.SelectedPaymentMethod,
            amountReceived: total);
    }

    private void CompleteCashCheckout(decimal total)
    {
        var cashWindow = new PosCashPaymentWindow(total) { Owner = this };
        if (ModelessDialogRunner.Show(cashWindow) != true)
        {
            return;
        }

        CheckoutAndCompleteSale(
            paymentMethod: "Cash",
            amountReceived: cashWindow.AmountTendered,
            paymentDetailNote: cashWindow.Change > 0
                ? $"Tendered {cashWindow.AmountTendered:0.00}, Change {cashWindow.Change:0.00}"
                : null);
    }

    private bool TryGetTotalPayable(out decimal total)
    {
        total = 0;
        if (_cartLines.Count == 0)
        {
            MessageBox.Show(this, "Cart is empty. Add products first.", "POS", MessageBoxButton.OK, MessageBoxImage.Information);
            FocusProductSearch();
            return false;
        }

        total = CalculateTotals().Total;
        return true;
    }

    private void SaveCurrentCartAsHold()
    {
        var hold = new PosHeldSale
        {
            HoldId = _heldSaleStore.GenerateNextHoldId(),
            HeldAt = DateTime.Now,
            Customer = ResolveCustomerName(),
            SalesPerson = ResolveSalesPersonName(),
            Warehouse = ResolveWarehouse(),
            Discount = ReadDecimal(DiscountTextBox?.Text),
            Shipping = ReadDecimal(ShippingTextBox?.Text),
            Lines = _cartLines.Select(CloneLine).ToList()
        };

        _heldSaleStore.Save(hold);
        StartNewCart();
        StatusTextBlock.Text = $"Sale held as {hold.HoldId}. Start a new sale or open Hold to restore.";
    }

    private void ShowHeldSalesPicker(bool replaceCurrentCart)
    {
        var holds = _heldSaleStore.LoadAll();
        if (holds.Count == 0)
        {
            MessageBox.Show(this, "No held sales found.", "POS Hold", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var picker = new PosHeldSalesWindow(_heldSaleStore) { Owner = this };
        if (ModelessDialogRunner.Show(picker) != true || picker.SelectedHold is null)
        {
            return;
        }

        if (!replaceCurrentCart && _cartLines.Count > 0)
        {
            var answer = MessageBox.Show(
                this,
                "Current cart has items. Replace with the held sale?",
                "POS Hold",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes)
            {
                return;
            }
        }

        RestoreHeldSale(picker.SelectedHold);
    }

    private void RestoreHeldSale(PosHeldSale hold)
    {
        _cartLines.Clear();
        foreach (var line in hold.Lines)
        {
            _cartLines.Add(CloneLine(line));
        }

        CustomerComboBox.Text = hold.Customer;
        if (!string.IsNullOrWhiteSpace(hold.SalesPerson))
        {
            SalesPersonComboBox.Text = hold.SalesPerson;
        }

        if (DiscountTextBox is not null)
        {
            DiscountTextBox.Text = hold.Discount.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (ShippingTextBox is not null)
        {
            ShippingTextBox.Text = hold.Shipping.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(hold.Warehouse))
        {
            WarehouseComboBox.Text = hold.Warehouse;
        }

        _heldSaleStore.Delete(hold.HoldId);
        NormalizeLineNumbers();
        DataGridRefreshHelper.RefreshItems(CartGrid, _cartLines);
        RecalculateCartTotals();
        StatusTextBlock.Text = $"Restored held sale {hold.HoldId}.";
        FocusProductSearch();
    }

    private void AddProductToCart(ProductCatalogItem product)
    {
        var warehouse = ResolveWarehouse();
        var existing = FindExistingCartLine(product);
        if (existing is not null)
        {
            var stockError = _stockAvailability.ValidateCartIncrement(product.Sku, product.Name, 1, _cartLines, warehouse);
            if (!string.IsNullOrWhiteSpace(stockError))
            {
                MessageBox.Show(this, stockError, "Insufficient Stock", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            existing.Quantity += 1;
        }
        else
        {
            var stockError = _stockAvailability.ValidateCartIncrement(product.Sku, product.Name, 1, _cartLines, warehouse);
            if (!string.IsNullOrWhiteSpace(stockError))
            {
                MessageBox.Show(this, stockError, "Insufficient Stock", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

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
                AdtRate = product.AdtRate,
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

    private void PrintLastButton_OnClick(object sender, RoutedEventArgs e) =>
        PrintLastInvoice(promptForPrinter: true);

    private void NewCartButton_OnClick(object sender, RoutedEventArgs e)
    {
        StartNewCart();
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void CheckoutAndCompleteSale(
        string paymentMethod = "Cash",
        decimal? amountReceived = null,
        string? paymentDetailNote = null)
    {
        if (_cartLines.Count == 0)
        {
            MessageBox.Show(this, "Cart is empty. Scan products first.", "POS", MessageBoxButton.OK, MessageBoxImage.Information);
            FocusProductSearch();
            return;
        }

        var warehouse = ResolveWarehouse();
        var stockError = _stockAvailability.ValidateSaleLines(_cartLines, warehouse);
        if (!string.IsNullOrWhiteSpace(stockError))
        {
            MessageBox.Show(this, stockError, "Insufficient Stock", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var salesSchema = _schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        var salesTable = _recordStore.Load(salesSchema);
        var invoiceNo = GenerateNextDocumentNumber(salesTable, "invoiceNo", "INV");
        var invoiceDate = DateTime.Now;
        var customer = ResolveCustomerName();
        var salesPerson = ResolveSalesPersonName();
        var discount = ReadDecimal(DiscountTextBox?.Text);
        var shipping = ReadDecimal(ShippingTextBox?.Text);

        NormalizeLineNumbers(invoiceNo, warehouse);
        var totals = CalculateTotals();
        var received = amountReceived ?? totals.Total;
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
        row["invoiceDate"] = TransactionDateTimeHelper.ToStorage(invoiceDate);
        row["customer"] = customer;
        row["warehouse"] = warehouse;
        row["subtotal"] = totals.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        row["taxAmount"] = totals.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture);
        row["taxPercent"] = totals.TaxPercent.ToString("0.##", CultureInfo.InvariantCulture);
        row["discount"] = discount.ToString("0.00", CultureInfo.InvariantCulture);
        row["shippingCharges"] = shipping.ToString("0.00", CultureInfo.InvariantCulture);
        row["invoiceTotal"] = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
        row["costAmount"] = totals.CostTotal.ToString("0.00", CultureInfo.InvariantCulture);
        row["quantity"] = totals.TotalQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        row["lineItemsCount"] = _cartLines.Count.ToString(CultureInfo.InvariantCulture);
        row["addPayment"] = "true";
        row["paymentAmount"] = recordedPayment.ToString("0.00", CultureInfo.InvariantCulture);
        row["paymentMethod"] = paymentMethod;
        row["paymentAccount"] = "POS";
        row["salesRep"] = string.IsNullOrWhiteSpace(salesPerson) ? "POS Terminal" : salesPerson;
        row["paymentReferenceNo"] = invoiceNo;
        row["paymentDate"] = TransactionDateTimeHelper.ToStorage(invoiceDate);
        row["paymentStatus"] = paymentStatus;
        SetIfColumnExists(row, "status", "Draft");
        row["postingStatus"] = "Draft";
        var notes = "Created via POS terminal";
        if (!string.IsNullOrWhiteSpace(paymentDetailNote))
        {
            notes += $" | {paymentDetailNote}";
        }

        SetIfColumnExists(row, "notes", notes);
        row["sku"] = _cartLines[0].Sku;
        row["productName"] = _cartLines[0].ProductName;
        row["unitPrice"] = _cartLines[0].UnitPrice.ToString("0.00", CultureInfo.InvariantCulture);

        salesTable.Rows.Add(row);
        _lineStore.Save("sales-lines.json", invoiceNo, _cartLines.ToList());

        string finalStatusMessage;
        var postedSuccessfully = false;
        if (AutoPostCheckBox.IsChecked == true)
        {
            try
            {
                var result = _workflowService.Post(salesSchema, salesTable, row);
                finalStatusMessage = $"{invoiceNo} saved and posted. {result.Summary}";
                postedSuccessfully = true;
            }
            catch (Exception ex)
            {
                _recordStore.Save(salesSchema, salesTable);
                finalStatusMessage = $"{invoiceNo} saved as Draft. Auto-post failed: {ex.Message}";
                MessageBox.Show(
                    this,
                    $"Invoice saved but GL posting failed:{Environment.NewLine}{Environment.NewLine}{ex.Message}{Environment.NewLine}{Environment.NewLine}Required accounts were checked/added in Chart of Accounts. Try Pay again after rebuilding the app, or post the invoice from Sales Invoices.",
                    "POS Auto-Post",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
        else
        {
            _recordStore.Save(salesSchema, salesTable);
            finalStatusMessage = $"{invoiceNo} saved successfully.";
        }

        if (recordedPayment > 0 && (postedSuccessfully || AutoPostCheckBox.IsChecked != true))
        {
            _paymentStore.AddApprovedPayment(new DocumentPaymentRecord
            {
                DocumentType = DocumentPaymentStore.SaleDocumentType,
                DocumentNo = invoiceNo,
                PartyName = customer,
                Amount = recordedPayment,
                PaymentDate = invoiceDate,
                PaymentMethod = paymentMethod,
                PaymentAccount = "POS",
                ReferenceNo = invoiceNo,
                Notes = "POS checkout"
            });
        }

        try
        {
            var linkResult = new GeneralLedgerLinkService(_recordStore, _schemaCatalog)
                .LinkSystem(_workflowService, tryPostDraftSales: AutoPostCheckBox.IsChecked == true);
            if (!string.IsNullOrWhiteSpace(linkResult.Summary) &&
                !linkResult.Summary.Contains("already linked", StringComparison.OrdinalIgnoreCase))
            {
                finalStatusMessage += $" {linkResult.Summary}";
            }
        }
        catch
        {
            // GL link is best-effort when chart accounts are still being configured.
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
        _lastShipping = shipping;
        _lastPaymentMethod = paymentMethod;
        _lastWarehouse = warehouse;

        StatusTextBlock.Text = finalStatusMessage;
        PrintPosReceiptAfterCheckout();
        StartNewCart();
    }

    private void PrintPosReceiptAfterCheckout()
    {
        if (string.IsNullOrWhiteSpace(_lastInvoiceNo) || _lastInvoiceLines.Count == 0)
        {
            return;
        }

        if (TryPrintToDefaultPrinter())
        {
            StatusTextBlock.Text = $"{StatusTextBlock.Text} Receipt sent to printer.";
            return;
        }

        var printDialog = new PrintDialog();
        if (printDialog.ShowDialog() == true)
        {
            PrintToDialog(printDialog);
            StatusTextBlock.Text = $"{StatusTextBlock.Text} Receipt printed.";
        }
    }

    private void PrintLastInvoice(bool promptForPrinter = true)
    {
        if (string.IsNullOrWhiteSpace(_lastInvoiceNo) || _lastInvoiceLines.Count == 0)
        {
            MessageBox.Show(this, "No completed POS bill found to print.", "POS Print", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (TryPrintToDefaultPrinter())
        {
            StatusTextBlock.Text = $"Reprinted receipt {_lastInvoiceNo}.";
            return;
        }

        if (!promptForPrinter)
        {
            return;
        }

        var printDialog = new PrintDialog();
        if (printDialog.ShowDialog() == true)
        {
            PrintToDialog(printDialog);
            StatusTextBlock.Text = $"Printed receipt {_lastInvoiceNo}.";
        }
    }

    private bool TryPrintToDefaultPrinter()
    {
        try
        {
            var defaultQueue = new LocalPrintServer().DefaultPrintQueue;
            if (defaultQueue is null)
            {
                return false;
            }

            var printDialog = new PrintDialog { PrintQueue = defaultQueue };
            PrintToDialog(printDialog);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void PrintToDialog(PrintDialog printDialog)
    {
        var document = BuildReceiptDocument();
        printDialog.PrintDocument(
            ((IDocumentPaginatorSource)document).DocumentPaginator,
            $"POS Receipt {_lastInvoiceNo}");
    }

    private FlowDocument BuildReceiptDocument()
    {
        var document = new FlowDocument
        {
            PageWidth = 280,
            ColumnWidth = 260,
            PagePadding = new Thickness(12, 8, 12, 8),
            FontFamily = new FontFamily("Consolas"),
            FontSize = 11
        };

        document.Blocks.Add(new Paragraph(new Bold(new Run("ASAP ERP - POS RECEIPT")))
        {
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 6)
        });
        document.Blocks.Add(new Paragraph(new Run($"Invoice: {_lastInvoiceNo}")));
        document.Blocks.Add(new Paragraph(new Run($"Date: {_lastInvoiceDate:yyyy-MM-dd HH:mm:ss}")));
        document.Blocks.Add(new Paragraph(new Run($"Customer: {_lastCustomer}")));
        if (!string.IsNullOrWhiteSpace(_lastWarehouse))
        {
            document.Blocks.Add(new Paragraph(new Run($"Location: {_lastWarehouse}")));
        }

        if (!string.IsNullOrWhiteSpace(_lastPaymentMethod))
        {
            document.Blocks.Add(new Paragraph(new Run($"Payment: {_lastPaymentMethod}")));
        }

        document.Blocks.Add(new Paragraph(new Run(new string('-', 32))));

        foreach (var line in _lastInvoiceLines)
        {
            var baseAmount = line.Quantity * line.UnitPrice;
            var lineTotal = baseAmount + (baseAmount * (line.GstRate / 100m));
            document.Blocks.Add(new Paragraph(new Run(
                $"{line.ProductName}{Environment.NewLine}" +
                $"  {line.Quantity:0.##} x {line.UnitPrice:0.00}  Tax {line.GstRate:0.##}%  = {lineTotal:0.00}")));
        }

        document.Blocks.Add(new Paragraph(new Run(new string('-', 32))));
        document.Blocks.Add(new Paragraph(new Run($"Subtotal : {_lastSubtotal:0.00}")));
        document.Blocks.Add(new Paragraph(new Run($"Tax      : {_lastTax:0.00}")));
        document.Blocks.Add(new Paragraph(new Run($"Discount : {_lastDiscount:0.00}")));
        if (_lastShipping > 0)
        {
            document.Blocks.Add(new Paragraph(new Run($"Shipping : {_lastShipping:0.00}")));
        }

        document.Blocks.Add(new Paragraph(new Bold(new Run($"Net Total: {_lastNetTotal:0.00}"))));
        document.Blocks.Add(new Paragraph(new Run($"Received : {_lastReceived:0.00}")));
        if (_lastChange > 0)
        {
            document.Blocks.Add(new Paragraph(new Run($"Change   : {_lastChange:0.00}")));
        }

        document.Blocks.Add(new Paragraph(new Run(new string('-', 32))));
        document.Blocks.Add(new Paragraph(new Run("Thank you for your purchase."))
        {
            TextAlignment = TextAlignment.Center
        });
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

        if (ShippingTextBox is not null)
        {
            ShippingTextBox.Text = "0";
        }

        StatusTextBlock.Text = "New cart started. Search or select products to add.";
        RecalculateCartTotals();
        FocusProductSearch();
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
            return baseAmount * (line.GstRate / 100m) + baseAmount * (line.AdtRate / 100m);
        });
        var discount = ReadDecimal(DiscountTextBox?.Text);
        if (discount < 0)
        {
            discount = 0;
        }

        var shipping = ReadDecimal(ShippingTextBox?.Text);
        if (shipping < 0)
        {
            shipping = 0;
        }

        var total = subtotal + tax - discount + shipping;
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
            ItemsCountTextBlock is null)
        {
            return;
        }

        var totals = CalculateTotals();

        ItemsCountTextBlock.Text = totals.TotalQuantity.ToString("0.##", CultureInfo.InvariantCulture);
        SubtotalTextBlock.Text = totals.Subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        TaxTextBlock.Text = totals.TaxAmount.ToString("0.00", CultureInfo.InvariantCulture);
        NetTotalTextBlock.Text = totals.Total.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private void FocusProductSearch()
    {
        ProductSearchTextBox.Focus();
        ProductSearchTextBox.SelectAll();
    }

    private void LoadSalesPersonOptions()
    {
        try
        {
            var lookup = new SalesPersonLookupService(_recordStore, _schemaCatalog);
            lookup.BindSalesPersonComboBox(SalesPersonComboBox);
        }
        catch
        {
            SalesPersonComboBox.ItemsSource = null;
        }
    }

    private string ResolveSalesPersonName()
    {
        var name = SalesPersonComboBox.SelectedItem?.ToString()?.Trim() ?? SalesPersonComboBox.Text.Trim();
        return string.IsNullOrWhiteSpace(name) ? string.Empty : name;
    }

    private void LoadStockLevels()
    {
        _stockBySku.Clear();
        try
        {
            var stockSchema = _schemaCatalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
            var stockTable = _recordStore.Load(stockSchema);
            foreach (DataRow row in stockTable.Rows)
            {
                var sku = ReadRowText(row, "sku");
                if (string.IsNullOrWhiteSpace(sku))
                {
                    continue;
                }

                var qty = ReadDecimal(row, "quantity");
                _stockBySku[sku] = _stockBySku.GetValueOrDefault(sku) + qty;
            }
        }
        catch
        {
            // Stock display is optional when stock levels are unavailable.
        }
    }

    private void RefreshProductFilterOptions()
    {
        if (ProductFilterComboBox is null)
        {
            return;
        }

        var previous = ProductFilterComboBox.SelectedItem?.ToString();
        var options = _productFilterMode switch
        {
            "Brand" => _catalogProducts
                .Select(tile => tile.Brand)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Cast<object>()
                .ToList(),
            "Category" => _catalogProducts
                .Select(tile => tile.Category)
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                .Cast<object>()
                .ToList(),
            _ => new List<object> { "All Products" }
        };

        if (_productFilterMode is not "All")
        {
            options.Insert(0, "All");
        }

        ProductFilterComboBox.ItemsSource = options;
        ProductFilterComboBox.SelectedItem = options.FirstOrDefault(item =>
            string.Equals(item?.ToString(), previous, StringComparison.OrdinalIgnoreCase)) ?? options.FirstOrDefault();
    }

    private void BindProductTiles()
    {
        if (ProductTilesItemsControl is null || ProductFilterComboBox is null)
        {
            return;
        }

        var filterValue = ProductFilterComboBox.SelectedItem?.ToString() ?? "All";
        IEnumerable<PosProductTile> tiles = _catalogProducts;
        if (_productFilterMode is not "All" && !filterValue.Equals("All", StringComparison.OrdinalIgnoreCase))
        {
            tiles = _productFilterMode switch
            {
                "Brand" => tiles.Where(tile => tile.Brand.Equals(filterValue, StringComparison.OrdinalIgnoreCase)),
                _ => tiles.Where(tile => tile.Category.Equals(filterValue, StringComparison.OrdinalIgnoreCase))
            };
        }

        ProductTilesItemsControl.ItemsSource = tiles
            .OrderBy(tile => tile.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void LoadWarehouseOptions()
    {
        var lookup = new LocationLookupService(_recordStore, _schemaCatalog);
        lookup.BindLocationComboBox(WarehouseComboBox, WarehouseComboBox.Text, isEditable: true);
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
        _lookupByName.Clear();
        _catalogProducts.Clear();

        var catalogResolver = new ProductCatalogResolver(_recordStore, _schemaCatalog);
        foreach (var item in catalogResolver.LoadActiveSellableProducts())
        {
            var parentRow = item.ParentRow;
            var product = new ProductCatalogItem
            {
                Name = item.DisplayName,
                Sku = item.Sku,
                Barcode = item.Barcode,
                Unit = item.Unit,
                Category = item.Category,
                Brand = item.Brand,
                CostPrice = item.CostPrice,
                SalePrice = item.SalePrice,
                TaxRate = ResolveProductGstRate(parentRow),
                AdtRate = ResolveProductAdtRate(parentRow),
                ProductRow = parentRow
            };

            if (string.IsNullOrWhiteSpace(product.Sku) && string.IsNullOrWhiteSpace(product.Barcode) && string.IsNullOrWhiteSpace(product.Name))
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

            if (!string.IsNullOrWhiteSpace(product.Name) && !_lookupByName.ContainsKey(product.Name))
            {
                _lookupByName[product.Name] = product;
            }

            var stockQty = !string.IsNullOrWhiteSpace(product.Sku) && _stockBySku.TryGetValue(product.Sku, out var qty)
                ? qty
                : 0m;
            var salePrice = product.SalePrice > 0 ? product.SalePrice : product.CostPrice;
            var thumbnail = ProductImageHelper.TryCreateThumbnailFromProductRow(
                ReadRowText(parentRow, "imageData"),
                ReadRowText(parentRow, "imagePath"));

            _catalogProducts.Add(new PosProductTile
            {
                Name = string.IsNullOrWhiteSpace(product.Name) ? product.Sku : product.Name,
                Sku = product.Sku,
                Category = product.Category,
                Brand = product.Brand,
                StockQty = stockQty,
                PriceText = salePrice.ToString("0.00", CultureInfo.InvariantCulture),
                StockText = $"{stockQty:0.##} {product.Unit} in stock",
                Thumbnail = thumbnail,
                HasThumbnail = thumbnail is not null,
                Product = product
            });
        }
    }

    private decimal ResolveProductGstRate(DataRow row) =>
        _taxScheduleService.ResolveProductLineRates(row, ResolveCustomerIsFiler()).GstRate;

    private decimal ResolveProductAdtRate(DataRow row) =>
        _taxScheduleService.ResolveProductLineRates(row, ResolveCustomerIsFiler()).AdtRate;

    private bool ResolveCustomerIsFiler()
    {
        var customerName = ResolveCustomerName();
        if (string.IsNullOrWhiteSpace(customerName))
        {
            return true;
        }

        try
        {
            var contactsSchema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
            var contacts = _recordStore.Load(contactsSchema);
            var row = contacts.Rows.Cast<DataRow>().FirstOrDefault(contact =>
                ReadRowText(contact, "contactName").Equals(customerName, StringComparison.OrdinalIgnoreCase));
            if (row is null)
            {
                return true;
            }

            return TaxScheduleService.IsCustomerFiler(ReadRowText(row, "filer", "Filer"));
        }
        catch
        {
            return true;
        }
    }

    private void RefreshCartTaxRates()
    {
        var isFiler = ResolveCustomerIsFiler();
        foreach (var line in _cartLines)
        {
            if (string.IsNullOrWhiteSpace(line.Sku))
            {
                continue;
            }

            DataRow? productRow = null;
            if (_lookupBySku.TryGetValue(line.Sku, out var catalogItem) && catalogItem.ProductRow is not null)
            {
                productRow = catalogItem.ProductRow;
            }
            else
            {
                var productsSchema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
                var products = _recordStore.Load(productsSchema);
                productRow = products.Rows.Cast<DataRow>()
                    .FirstOrDefault(row => ReadRowText(row, "sku").Equals(line.Sku, StringComparison.OrdinalIgnoreCase));
            }

            if (productRow is null)
            {
                continue;
            }

            var rates = _taxScheduleService.ResolveProductLineRates(productRow, isFiler);
            line.GstRate = rates.GstRate;
            line.AdtRate = rates.AdtRate;
        }

        RecalculateCartTotals();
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
        if (!string.IsNullOrWhiteSpace(warehouse))
        {
            return warehouse;
        }

        return new LocationLookupService(_recordStore, _schemaCatalog).ResolveDefaultLocation();
    }

    private string ResolveCustomerName()
    {
        var customer = (CustomerComboBox.Text ?? string.Empty).Trim();
        return string.IsNullOrWhiteSpace(customer) ? "Walk-in Customer" : customer;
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
        public string Category { get; init; } = "General";
        public string Brand { get; init; } = string.Empty;
        public decimal CostPrice { get; init; }
        public decimal SalePrice { get; init; }
        public decimal TaxRate { get; init; }

        public decimal AdtRate { get; init; }

        public DataRow? ProductRow { get; init; }
    }

    private void CustomerComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshCartTaxRates();
    }

    private void CustomerComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        RefreshCartTaxRates();
    }

    private sealed class PosProductTile
    {
        public string Name { get; init; } = string.Empty;
        public string Sku { get; init; } = string.Empty;
        public string Category { get; init; } = string.Empty;
        public string Brand { get; init; } = string.Empty;
        public decimal StockQty { get; init; }
        public string StockText { get; init; } = string.Empty;
        public string PriceText { get; init; } = string.Empty;
        public ImageSource? Thumbnail { get; init; }
        public bool HasThumbnail { get; init; }
        public ProductCatalogItem Product { get; init; } = null!;
    }
}
