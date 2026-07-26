using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PurchaseOrderDetailsWindow : Window
{
    private readonly Dictionary<string, string> _poValues;
    private readonly DocumentLineStore _lineStore;
    private readonly DocumentCalculationService _calculationService;
    private readonly PurchaseOrderFulfillmentService _fulfillment;
    private readonly PurchaseRecordService _purchaseRecord;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly PurchaseAutoPostService? _purchaseAutoPost;
    private readonly PaymentRecordingService? _paymentRecording;
    private readonly DocumentPaymentStore? _documentPaymentStore;

    public PurchaseOrderDetailsWindow(
        IDictionary<string, string> poValues,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        PurchaseOrderFulfillmentService fulfillment,
        PurchaseRecordService purchaseRecord,
        ModuleSchemaCatalog schemaCatalog,
        PurchaseAutoPostService? purchaseAutoPost = null,
        PaymentRecordingService? paymentRecording = null,
        DocumentPaymentStore? documentPaymentStore = null)
    {
        InitializeComponent();
        _poValues = new Dictionary<string, string>(poValues, StringComparer.OrdinalIgnoreCase);
        _lineStore = lineStore;
        _calculationService = calculationService;
        _fulfillment = fulfillment;
        _purchaseRecord = purchaseRecord;
        _schemaCatalog = schemaCatalog;
        _purchaseAutoPost = purchaseAutoPost;
        _paymentRecording = paymentRecording;
        _documentPaymentStore = documentPaymentStore;
        RenderDetails();
    }

    public bool DataChanged { get; private set; }

    public bool PurchaseOrderDeleted { get; private set; }

    public string PoNo => ReadValue("poNo");

    private void RenderDetails()
    {
        var poNo = PoNo;
        Title = $"Purchase Order — {poNo}";
        HeaderTitleText.Text = $"Purchase Order Details — {poNo}";

        SupplierText.Text = DisplayOrDash(ReadValue("supplier"));
        PoDateText.Text = FormatDate(ReadValue("poDate"));
        ReferenceNoText.Text = DisplayOrDash(ReadValue("referenceNo"));
        LocationText.Text = DisplayOrDash(ReadValue("location"));

        SubtotalText.Text = FormatAmount(ReadValue("subtotal"));
        TaxText.Text = FormatAmount(ReadValue("taxAmount"));
        ShippingText.Text = FormatAmount(ReadValue("shipping"));
        TotalText.Text = FormatAmount(ReadValue("poAmount"));

        var summary = _fulfillment.GetFulfillment(poNo);
        PoStatusText.Text = summary.Status.ToUpperInvariant();
        OrderedQtyCardText.Text = summary.OrderedQty.ToString("0.00", CultureInfo.InvariantCulture);
        ReceivedQtyCardText.Text = summary.ReceivedQty.ToString("0.00", CultureInfo.InvariantCulture);
        PendingQtyCardText.Text = summary.PendingQty.ToString("0.00", CultureInfo.InvariantCulture);

        OrderItemsGrid.ItemsSource = _fulfillment.BuildDetailLineRows(poNo);
        RelatedPurchasesGrid.ItemsSource = summary.RelatedPurchases;

        var isFullyReceived = summary.IsFullyReceived;
        var isClosed = summary.Status.Equals("Closed", StringComparison.OrdinalIgnoreCase) ||
                       summary.Status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);
        CreateReceiptButton.IsEnabled = !isFullyReceived && !isClosed;
        EditButton.IsEnabled = !IsReadOnlyStatus(summary.Status);
        ClosePoButton.IsEnabled = !isFullyReceived && !isClosed;
        DeleteButton.IsEnabled = _fulfillment.CanDeletePurchaseOrder(poNo);
    }

    private void CreateReceiptButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (PurchaseOrderReceiptHelper.TryCreateReceipt(
                this,
                PoNo,
                _poValues,
                _lineStore,
                _calculationService,
                _fulfillment,
                _purchaseRecord,
                out _,
                _purchaseAutoPost,
                _paymentRecording,
                _documentPaymentStore))
        {
            DataChanged = true;
            RefreshPoValuesFromStore();
            RenderDetails();
        }
    }

    private void EditButton_OnClick(object sender, RoutedEventArgs e)
    {
        var wizard = new PurchaseOrderWizardWindow(
            isEditMode: true,
            _lineStore,
            _calculationService,
            _poValues,
            isReadOnly: false) { Owner = this };

        if (ModelessDialogRunner.Show(wizard) == true)
        {
            foreach (var pair in wizard.Values)
            {
                if (pair.Value is not null)
                {
                    _poValues[pair.Key] = pair.Value;
                }
            }

            DataChanged = true;
            RefreshPoValuesFromStore();
            RenderDetails();
        }
    }

    private void ClosePoButton_OnClick(object sender, RoutedEventArgs e)
    {
        var result = MessageBox.Show(
            this,
            $"Close Purchase Order {PoNo}? Remaining pending quantity will stay on record but no more receipts can be created.",
            "Close Purchase Order",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        if (_fulfillment.ClosePurchaseOrder(PoNo))
        {
            DataChanged = true;
            RefreshPoValuesFromStore();
            RenderDetails();
        }
    }

    private void DeleteButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (!_fulfillment.CanDeletePurchaseOrder(PoNo))
        {
            MessageBox.Show(
                this,
                "This purchase order cannot be deleted because related purchases already exist.",
                "Delete Purchase Order",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var result = MessageBox.Show(
            this,
            $"Delete Purchase Order {PoNo}? This cannot be undone.",
            "Delete Purchase Order",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        if (_fulfillment.DeletePurchaseOrder(PoNo))
        {
            PurchaseOrderDeleted = true;
            DataChanged = true;
            Close();
        }
    }

    private void ViewRelatedPurchaseButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not PurchaseOrderRelatedPurchase related)
        {
            return;
        }

        var purchasesSchema = _schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var recordStore = new JsonRecordStore("AsapErpClone");
        var table = recordStore.Load(purchasesSchema);
        var row = table.Rows.Cast<System.Data.DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("purchaseNo") &&
                string.Equals(item["purchaseNo"]?.ToString()?.Trim(), related.PurchaseNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            MessageBox.Show(this, "Purchase record was not found.", "View Purchase", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var initialValues = purchasesSchema.Fields.ToDictionary(
            field => field.Key,
            field => row[field.Key]?.ToString() ?? string.Empty);

        var wizard = new PurchaseWizardWindow(
            isEditMode: true,
            _lineStore,
            _calculationService,
            initialValues,
            isViewOnly: true) { Owner = this };
        ModelessDialogRunner.Show(wizard);
    }

    private void BackButton_OnClick(object sender, RoutedEventArgs e) => Close();

    private void PrintDocumentButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.Print(this, BuildPrintModel());

    private void SavePdfButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.ExportPdf(this, BuildPrintModel());

    private ErpDocumentPrintModel BuildPrintModel()
    {
        var lines = _lineStore.Load("purchase-order-lines.json", PoNo);
        var subtotal = ReadDecimal(ReadValue("subtotal"));
        var tax = ReadDecimal(ReadValue("taxAmount"));
        var shipping = ReadDecimal(ReadValue("shipping"));
        var discount = ReadDecimal(ReadValue("discount"));
        var total = ReadDecimal(ReadValue("poAmount"));
        if (total <= 0)
        {
            total = subtotal + tax + shipping - discount;
        }

        return new ErpDocumentPrintModel
        {
            DocumentTitle = "Purchase Order",
            DocumentNumber = PoNo,
            PartyLabel = "Supplier",
            PartyName = ReadValue("supplier"),
            HeaderFields =
            [
                new ErpDocumentPrintField { Label = "PO Date", Value = FormatStoredDate(ReadValue("poDate")) },
                new ErpDocumentPrintField { Label = "Expected Delivery", Value = FormatStoredDate(ReadValue("expectedDate")) },
                new ErpDocumentPrintField { Label = "Reference No", Value = ReadValue("referenceNo") },
                new ErpDocumentPrintField { Label = "Terms (Days)", Value = ReadValue("termsDays") },
                new ErpDocumentPrintField { Label = "Location", Value = ReadValue("location") },
                new ErpDocumentPrintField { Label = "Status", Value = ReadValue("poStatus", "Pending") }
            ],
            Lines = lines,
            AmountLines =
            [
                new ErpDocumentPrintAmountLine { Label = "Subtotal", Value = subtotal.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Tax", Value = tax.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Shipping", Value = shipping.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Discount", Value = discount.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Grand Total", Value = total.ToString("0.00", CultureInfo.InvariantCulture), IsGrandTotal = true }
            ],
            Notes = ReadValue("notes")
        };
    }

    private static string FormatStoredDate(string value) =>
        TransactionDateTimeHelper.TryParseNullable(value)?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? DisplayOrDash(value);

    private void RefreshPoValuesFromStore()
    {
        var schema = _schemaCatalog.GetSchemaOrDefault("purchase-orders-list", "Purchase Orders");
        var recordStore = new JsonRecordStore("AsapErpClone");
        var table = recordStore.Load(schema);
        var row = table.Rows.Cast<System.Data.DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("poNo") &&
                string.Equals(item["poNo"]?.ToString()?.Trim(), PoNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return;
        }

        foreach (var field in schema.Fields)
        {
            _poValues[field.Key] = row[field.Key]?.ToString() ?? string.Empty;
        }
    }

    private static bool IsReadOnlyStatus(string status) =>
        status.Equals("Completed", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Received", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Closed", StringComparison.OrdinalIgnoreCase) ||
        status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);

    private string ReadValue(string key, string fallback = "") =>
        _poValues.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : fallback;

    private static string DisplayOrDash(string value) => string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static string FormatAmount(string value) =>
        decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)
            ? amount.ToString("0.00", CultureInfo.InvariantCulture)
            : "0.00";

    private static decimal ReadDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) ? amount : 0m;

    private static string FormatDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture)
            : DisplayOrDash(value);
}
