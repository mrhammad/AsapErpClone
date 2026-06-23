using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using Microsoft.Win32;

namespace AsapErpClone.Wpf.Views;

public partial class LoadFormWizardWindow : Window
{
    private readonly bool _isViewOnly;
    private readonly DocumentLineStore _lineStore;
    private readonly JsonRecordStore _recordStore;
    private readonly LoadFormInvoiceStore _invoiceStore;
    private readonly LoadFormService _loadFormService;
    private readonly CompanyProfileService _companyProfileService;
    private readonly SalesPersonLookupService _salesPersonLookup;
    private readonly ObservableCollection<LoadFormInvoiceEntry> _invoices = [];
    private readonly ObservableCollection<LoadFormPendingInvoiceRow> _pendingInvoices = [];
    private readonly ObservableCollection<LoadFormSkuSummaryRow> _skuSummary = [];
    private readonly HashSet<string> _originalInvoiceNos = new(StringComparer.OrdinalIgnoreCase);
    private bool _isEditMode;
    private bool _isInitializing;
    private bool _isLoadingExistingForm;

    public LoadFormWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        IDictionary<string, string>? initialValues = null,
        bool isViewOnly = false)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewOnly = isViewOnly;
        _lineStore = lineStore;
        _recordStore = new JsonRecordStore("AsapErpClone");
        _invoiceStore = new LoadFormInvoiceStore("AsapErpClone");
        var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _loadFormService = new LoadFormService(_recordStore, _lineStore, _invoiceStore, schemaCatalog);
        _companyProfileService = new CompanyProfileService(_recordStore, schemaCatalog);
        _salesPersonLookup = new SalesPersonLookupService(_recordStore);

        HeaderTitleText.Text = isViewOnly
            ? "View Load Form"
            : isEditMode
                ? "Edit Load Form"
                : "Create Load Form";

        StatusComboBox.SelectedIndex = 0;
        LoadFormDatePicker.SelectedDate = DateTime.Today;
        InvoicesGrid.ItemsSource = _invoices;
        PendingInvoicesGrid.ItemsSource = _pendingInvoices;
        SkuSummaryGrid.ItemsSource = _skuSummary;

        LoadCustomerOptions();
        LoadSalesPersonOptions();
        RefreshExistingLoadFormOptions();

        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }
        else if (!isEditMode)
        {
            LoadFormNoTextBox.Text = _loadFormService.GenerateNextLoadFormNo();
        }

        UpdateSummary();
        RefreshPendingInvoices();

        if (_isViewOnly)
        {
            ApplyViewOnlyMode();
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadCustomerOptions()
    {
        try
        {
            var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
            var contactsSchema = schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
            var contactsTable = _recordStore.Load(contactsSchema);
            var customers = contactsTable.Rows.Cast<DataRow>()
                .Where(row => ReadRowText(row, "contactType").Contains("Customer", StringComparison.OrdinalIgnoreCase))
                .Select(row => ReadRowText(row, "contactName", ReadRowText(row, "businessName")))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            CustomerComboBox.ItemsSource = customers;
        }
        catch
        {
            CustomerComboBox.ItemsSource = null;
        }
    }

    private void LoadSalesPersonOptions()
    {
        var options = _salesPersonLookup.LoadActiveSalesPersonNames();
        DeliverymanComboBox.ItemsSource = options;
        OrderBookerComboBox.ItemsSource = options;
    }

    private void RefreshExistingLoadFormOptions()
    {
        var currentNo = LoadFormNoTextBox.Text.Trim();
        ExistingLoadFormComboBox.ItemsSource = _loadFormService.GetOpenLoadForms(currentNo);
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        _isInitializing = true;
        LoadFormNoTextBox.Text = GetValue(values, "loadFormNo");
        LoadFormDatePicker.SelectedDate = ParseDate(GetValue(values, "loadFormDate")) ?? DateTime.Today;
        SelectComboByText(StatusComboBox, GetValue(values, "status", "Open"));
        PjpNameTextBox.Text = GetValue(values, "pjpName");
        DeliverymanComboBox.Text = GetValue(values, "deliveryman");
        OrderBookerComboBox.Text = GetValue(values, "orderBooker");
        NotesTextBox.Text = GetValue(values, "notes");

        var loadFormNo = LoadFormNoTextBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(loadFormNo))
        {
            foreach (var entry in _invoiceStore.Load(loadFormNo))
            {
                _invoices.Add(entry);
                _originalInvoiceNos.Add(entry.InvoiceNo);
            }
        }

        _isInitializing = false;
        SelectDefaultInvoiceForSummary();
        UpdateSelectedCustomersSummary();
        RefreshSkuSummary();
        UpdateSummary();
        RefreshExistingLoadFormOptions();
        RefreshPendingInvoices();
    }

    private void CustomerComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        if (CustomerComboBox.SelectedItem is string selectedCustomer &&
            !string.IsNullOrWhiteSpace(selectedCustomer))
        {
            CustomerComboBox.Text = selectedCustomer;
        }

        UpdateCustomerDetails();
        RefreshPendingInvoices();
    }

    private void CustomerComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        UpdateCustomerDetails();
        RefreshPendingInvoices();
    }

    private void ExistingLoadFormComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isInitializing || _isLoadingExistingForm || _isViewOnly)
        {
            return;
        }

        if (ExistingLoadFormComboBox.SelectedItem is not LoadFormService.LoadFormSummaryOption selected)
        {
            return;
        }

        if (selected.LoadFormNo.Equals(LoadFormNoTextBox.Text.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_invoices.Count > 0 &&
            MessageBox.Show(
                this,
                "Loading another load form will replace the current form on screen. Continue?",
                "Load Existing Load Form",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            _isInitializing = true;
            ExistingLoadFormComboBox.SelectedItem = null;
            _isInitializing = false;
            return;
        }

        var header = _loadFormService.LoadLoadFormHeader(selected.LoadFormNo);
        if (header is null)
        {
            MessageBox.Show(this, "Selected load form could not be found.", "Load Form", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _isLoadingExistingForm = true;
        _invoices.Clear();
        _originalInvoiceNos.Clear();
        _pendingInvoices.Clear();
        LoadValues(header);
        _isLoadingExistingForm = false;
        _isEditMode = true;
        HeaderTitleText.Text = "Edit Load Form";
        ExistingLoadFormComboBox.SelectedItem = null;
    }

    private void NewLoadFormButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly)
        {
            return;
        }

        if (_invoices.Count > 0 &&
            MessageBox.Show(
                this,
                "Start a new load form? Unsaved changes on the current form will be lost.",
                "New Load Form",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _isInitializing = true;
        _invoices.Clear();
        _originalInvoiceNos.Clear();
        _pendingInvoices.Clear();
        LoadFormNoTextBox.Text = _loadFormService.GenerateNextLoadFormNo();
        LoadFormDatePicker.SelectedDate = DateTime.Today;
        StatusComboBox.SelectedIndex = 0;
        PjpNameTextBox.Text = string.Empty;
        DeliverymanComboBox.Text = string.Empty;
        OrderBookerComboBox.Text = string.Empty;
        NotesTextBox.Text = string.Empty;
        CustomerComboBox.SelectedItem = null;
        CustomerComboBox.Text = string.Empty;
        CustomerDetailsText.Text = "Select a customer to view details and pending delivery invoices.";
        ExistingLoadFormComboBox.SelectedItem = null;
        _isInitializing = false;

        SelectDefaultInvoiceForSummary();
        UpdateSelectedCustomersSummary();
        RefreshSkuSummary();
        UpdateSummary();
        RefreshExistingLoadFormOptions();
        RefreshPendingInvoices();
        HeaderTitleText.Text = "Create Load Form";
    }

    private void UpdateCustomerDetails()
    {
        var customer = ResolveSelectedCustomer();
        if (string.IsNullOrWhiteSpace(customer))
        {
            CustomerDetailsText.Text = "Select a customer to view details and pending delivery invoices.";
            return;
        }

        var row = _loadFormService.FindContactRow(customer);
        if (row is null)
        {
            CustomerDetailsText.Text = $"Customer: {customer}";
            return;
        }

        CustomerDetailsText.Text =
            $"Code: {ReadRowText(row, "contactCode")}\n" +
            $"Name: {ReadRowText(row, "contactName", ReadRowText(row, "businessName"))}\n" +
            $"Business: {ReadRowText(row, "businessName")}\n" +
            $"Mobile: {ReadRowText(row, "mobile")}    Phone: {ReadRowText(row, "phone")}\n" +
            $"Address: {ReadRowText(row, "billingAddress")}, {ReadRowText(row, "city")}, {ReadRowText(row, "province")}\n" +
            $"NTN: {ReadRowText(row, "ntnNumber")}    GST: {ReadRowText(row, "gstNumber")}    CNIC: {ReadRowText(row, "cnic")}";
    }

    private void RefreshPendingInvoices()
    {
        _pendingInvoices.Clear();
        if (_isViewOnly)
        {
            return;
        }

        var customer = ResolveSelectedCustomer();
        if (string.IsNullOrWhiteSpace(customer))
        {
            return;
        }

        var loadFormNo = LoadFormNoTextBox.Text.Trim();
        foreach (var row in _loadFormService.GetPendingInvoicesForCustomer(
                     customer,
                     string.IsNullOrWhiteSpace(loadFormNo) ? null : loadFormNo,
                     _invoices.Select(item => item.InvoiceNo).ToList()))
        {
            _pendingInvoices.Add(row);
        }
    }

    private string ResolveSelectedCustomer()
    {
        if (CustomerComboBox.SelectedItem is string selectedCustomer &&
            !string.IsNullOrWhiteSpace(selectedCustomer))
        {
            return selectedCustomer.Trim();
        }

        return CustomerComboBox.Text.Trim();
    }

    private void SelectAllPendingButton_OnClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in _pendingInvoices)
        {
            row.IsSelected = true;
        }

        PendingInvoicesGrid.Items.Refresh();
    }

    private void ClearPendingSelectionButton_OnClick(object sender, RoutedEventArgs e)
    {
        foreach (var row in _pendingInvoices)
        {
            row.IsSelected = false;
        }

        PendingInvoicesGrid.Items.Refresh();
    }

    private void PendingInvoiceSelectCheckBox_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox checkBox || checkBox.DataContext is not LoadFormPendingInvoiceRow row)
        {
            return;
        }

        row.IsSelected = checkBox.IsChecked == true;
        PendingInvoicesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        PendingInvoicesGrid.CommitEdit(DataGridEditingUnit.Row, true);
    }

    private void AddSelectedInvoicesButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly)
        {
            return;
        }

        var selectedRows = _pendingInvoices.Where(item => item.IsSelected).ToList();
        if (selectedRows.Count == 0)
        {
            MessageBox.Show(this, "Select at least one pending invoice.", "Load Form", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var added = 0;
        foreach (var selected in selectedRows)
        {
            if (_invoices.Any(item => item.InvoiceNo.Equals(selected.InvoiceNo, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            try
            {
                _invoices.Add(_loadFormService.BuildInvoiceEntry(selected.InvoiceNo));
                added++;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Load Form", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        if (added == 0)
        {
            MessageBox.Show(this, "Selected invoices are already part of this load form.", "Load Form", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        SelectDefaultInvoiceForSummary();
        RefreshSkuSummary();
        UpdateSummary();
        UpdateSelectedCustomersSummary();
        RefreshPendingInvoices();
    }

    private void RemoveInvoiceButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly || InvoicesGrid.SelectedItem is not LoadFormInvoiceEntry selected)
        {
            return;
        }

        _invoices.Remove(selected);
        SelectDefaultInvoiceForSummary();
        RefreshSkuSummary();
        UpdateSummary();
        UpdateSelectedCustomersSummary();
        RefreshPendingInvoices();
    }

    private void InvoicesGrid_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RefreshSkuSummary();
    }

    private void RefreshSkuSummary()
    {
        _skuSummary.Clear();
        var invoiceNumbers = InvoicesGrid.SelectedItem is LoadFormInvoiceEntry selected
            ? [selected.InvoiceNo]
            : _invoices.Take(1).Select(item => item.InvoiceNo);

        foreach (var row in _loadFormService.BuildSkuSummary(invoiceNumbers))
        {
            _skuSummary.Add(row);
        }
    }

    private void SelectDefaultInvoiceForSummary()
    {
        if (_invoices.Count == 0)
        {
            InvoicesGrid.SelectedItem = null;
            return;
        }

        if (InvoicesGrid.SelectedItem is LoadFormInvoiceEntry selected && _invoices.Contains(selected))
        {
            return;
        }

        InvoicesGrid.SelectedItem = _invoices[0];
    }

    private void UpdateSelectedCustomersSummary()
    {
        if (_invoices.Count == 0)
        {
            SelectedCustomersText.Text = "No invoices added yet.";
            return;
        }

        var customers = _invoices
            .Select(item => item.Customer)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        SelectedCustomersText.Text =
            $"Customers on load form ({customers.Count}): {string.Join(", ", customers)}";
    }

    private void UpdateSummary()
    {
        var totalAmount = _invoices.Sum(item => item.InvoiceAmount);
        var totalUnits = _invoices.Sum(item => item.IssuedUnits);
        var customerCount = _invoices
            .Select(item => item.Customer)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        SummaryText.Text =
            $"Customers: {customerCount}    Invoices: {_invoices.Count}    Units: {totalUnits:0.##}    Amount: {totalAmount:0.00}";
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly)
        {
            return;
        }

        if (!TryBuildValues(out var message))
        {
            MessageBox.Show(this, message, "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var loadFormNo = Values["loadFormNo"] ?? string.Empty;
        var loadFormStatus = Values["status"] ?? "Open";
        var currentInvoiceNos = _invoices.Select(item => item.InvoiceNo).ToList();

        _invoiceStore.Save(loadFormNo, _invoices.ToList());
        _loadFormService.SyncInvoiceDeliveryStatuses(
            loadFormNo,
            _originalInvoiceNos,
            currentInvoiceNos,
            loadFormStatus);

        _originalInvoiceNos.Clear();
        foreach (var invoiceNo in currentInvoiceNos)
        {
            _originalInvoiceNos.Add(invoiceNo);
        }

        _isEditMode = true;
        HeaderTitleText.Text = "Edit Load Form";
        RefreshExistingLoadFormOptions();
        MessageBox.Show(this, "Load form saved.", "Load Form", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private bool TryBuildValues(out string message)
    {
        message = string.Empty;
        var loadFormNo = LoadFormNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(loadFormNo))
        {
            message = "Load Form No is required.";
            return false;
        }

        if (_invoices.Count == 0)
        {
            message = "Add at least one invoice to the load form.";
            return false;
        }

        Values["loadFormNo"] = loadFormNo;
        Values["loadFormDate"] = (LoadFormDatePicker.SelectedDate ?? DateTime.Today)
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["customer"] = LoadFormService.BuildCustomersSummary(_invoices);
        Values["customerCode"] = LoadFormService.BuildCustomerCodesSummary(_loadFormService, _invoices);
        Values["deliveryman"] = DeliverymanComboBox.Text.Trim();
        Values["orderBooker"] = OrderBookerComboBox.Text.Trim();
        Values["pjpName"] = PjpNameTextBox.Text.Trim();
        Values["status"] = GetComboText(StatusComboBox, "Open");
        Values["notes"] = NotesTextBox.Text.Trim();
        Values["invoiceCount"] = _invoices.Count.ToString(CultureInfo.InvariantCulture);
        Values["totalUnits"] = _invoices.Sum(item => item.IssuedUnits).ToString("0.##", CultureInfo.InvariantCulture);
        Values["totalAmount"] = _invoices.Sum(item => item.InvoiceAmount).ToString("0.00", CultureInfo.InvariantCulture);
        return true;
    }

    private LoadFormPrintModel BuildPrintModel()
    {
        var headerValues = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["loadFormNo"] = LoadFormNoTextBox.Text.Trim(),
            ["loadFormDate"] = (LoadFormDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["customer"] = LoadFormService.BuildCustomersSummary(_invoices),
            ["customerCode"] = LoadFormService.BuildCustomerCodesSummary(_loadFormService, _invoices),
            ["deliveryman"] = DeliverymanComboBox.Text.Trim(),
            ["orderBooker"] = OrderBookerComboBox.Text.Trim(),
            ["pjpName"] = PjpNameTextBox.Text.Trim(),
            ["status"] = GetComboText(StatusComboBox, "Open")
        };

        return _loadFormService.BuildPrintModel(headerValues, _invoices.ToList(), _companyProfileService.Load());
    }

    private void SavePdfButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_invoices.Count == 0)
        {
            MessageBox.Show(this, "Add at least one invoice before exporting to PDF.", "Save PDF", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Save Load Form PDF",
            Filter = "PDF files (*.pdf)|*.pdf",
            FileName = $"{LoadFormNoTextBox.Text.Trim()}.pdf"
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        LoadFormPrintBuilder.GeneratePdf(dialog.FileName, BuildPrintModel());
        MessageBox.Show(this, $"PDF saved to:\n{dialog.FileName}", "Save PDF", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void ApplyViewOnlyMode()
    {
        SaveButton.Visibility = Visibility.Collapsed;
        CancelButton.Content = "Close";
        SavePdfButton.IsEnabled = true;
        NewLoadFormButton.IsEnabled = false;
        AddSelectedInvoicesButton.IsEnabled = false;
        RemoveInvoiceButton.IsEnabled = false;
        SelectAllPendingButton.IsEnabled = false;
        ClearPendingSelectionButton.IsEnabled = false;
        ExistingLoadFormComboBox.IsEnabled = false;

        foreach (var child in EnumerateInputControls(this))
        {
            if (ReferenceEquals(child, CancelButton) ||
                ReferenceEquals(child, SavePdfButton))
            {
                continue;
            }

            child.IsEnabled = false;
        }
    }

    private static IEnumerable<Control> EnumerateInputControls(DependencyObject parent)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Control control)
            {
                yield return control;
            }

            foreach (var nested in EnumerateInputControls(child))
            {
                yield return nested;
            }
        }
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "") =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;

    private static string GetComboText(ComboBox combo, string fallback)
    {
        return combo.SelectedItem switch
        {
            ComboBoxItem item => item.Content?.ToString()?.Trim() ?? fallback,
            null => string.IsNullOrWhiteSpace(combo.Text) ? fallback : combo.Text.Trim(),
            var selected => selected.ToString()?.Trim() ?? fallback
        };
    }

    private static void SelectComboByText(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in combo.Items)
        {
            var text = item switch
            {
                ComboBoxItem comboItem => comboItem.Content?.ToString(),
                _ => item?.ToString()
            };

            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.IsEditable)
        {
            combo.Text = value;
        }
    }

    private static DateTime? ParseDate(string text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed) ? parsed : null;

    private static string ReadRowText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }
}

