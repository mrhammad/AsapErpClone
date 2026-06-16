using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PaymentSupervisionView : UserControl
{
    private PaymentSupervisionService? _service;
    private readonly ObservableCollection<PaymentQueueRow> _rows = [];
    private PaymentSupervisionFilter _filter = new();

    public PaymentSupervisionView()
    {
        InitializeComponent();
        PaymentQueueGrid.ItemsSource = _rows;
        ConfigureFilterCombos();
    }

    public event EventHandler<PaymentQueueRow>? ViewPaymentRequested;

    public event EventHandler<PaymentQueueRow>? ApprovePaymentRequested;

    public event EventHandler<PaymentQueueRow>? RejectPaymentRequested;

    public void Initialize(PaymentSupervisionService service)
    {
        _service = service;
        ReloadContactOptions();
        ResetFilters();
    }

    public void RefreshQueue() => ApplyFilters();

    private void ConfigureFilterCombos()
    {
        StatusFilterCombo.ItemsSource = new[] { "All Status", "Pending", "Approved", "Rejected" };
        TypeFilterCombo.ItemsSource = new[] { "All Types", "Sale", "Purchase", "Opening Balance" };
        MethodFilterCombo.ItemsSource = new[] { "All Methods", "Cash", "Cheque", "Card", "Bank", "Bank Transfer", "Mobile Wallet" };
    }

    private void ReloadContactOptions()
    {
        if (_service is null)
        {
            return;
        }

        var contacts = new List<string> { "All Contacts" };
        contacts.AddRange(_service.LoadContactOptions());
        ContactFilterCombo.ItemsSource = contacts;
        ContactFilterCombo.SelectedIndex = 0;
    }

    private void ApplyFiltersButton_OnClick(object sender, RoutedEventArgs e) => ApplyFilters();

    private void ResetFiltersButton_OnClick(object sender, RoutedEventArgs e) => ResetFilters();

    private void SearchTextBox_OnTextChanged(object sender, TextChangedEventArgs e) => ApplyFilters();

    private void ResetFilters()
    {
        StatusFilterCombo.SelectedIndex = 1;
        TypeFilterCombo.SelectedIndex = 0;
        MethodFilterCombo.SelectedIndex = 0;
        ContactFilterCombo.SelectedIndex = 0;
        DateFromPicker.SelectedDate = null;
        DateToPicker.SelectedDate = null;
        CreditFromPicker.SelectedDate = null;
        CreditToPicker.SelectedDate = null;
        SearchTextBox.Text = string.Empty;
        ApplyFilters();
    }

    private void ApplyFilters()
    {
        if (_service is null)
        {
            return;
        }

        _filter = BuildFilter();
        _rows.Clear();
        foreach (var row in _service.LoadQueueRows(_filter))
        {
            _rows.Add(row);
        }
    }

    private PaymentSupervisionFilter BuildFilter()
    {
        var status = StatusFilterCombo.SelectedItem?.ToString() ?? "All Status";
        var type = TypeFilterCombo.SelectedItem?.ToString() ?? "All Types";
        var method = MethodFilterCombo.SelectedItem?.ToString() ?? "All Methods";
        var contact = ContactFilterCombo.Text.Trim();
        if (string.IsNullOrWhiteSpace(contact))
        {
            contact = ContactFilterCombo.SelectedItem?.ToString() ?? "All Contacts";
        }

        return new PaymentSupervisionFilter
        {
            IncludeAllStatuses = status.Equals("All Status", StringComparison.OrdinalIgnoreCase),
            Status = status,
            IncludeAllTypes = type.Equals("All Types", StringComparison.OrdinalIgnoreCase),
            Type = type,
            IncludeAllMethods = method.Equals("All Methods", StringComparison.OrdinalIgnoreCase),
            Method = method,
            IncludeAllContacts = contact.Equals("All Contacts", StringComparison.OrdinalIgnoreCase),
            Contact = contact,
            DateFrom = DateFromPicker.SelectedDate,
            DateTo = DateToPicker.SelectedDate,
            CreditFrom = CreditFromPicker.SelectedDate,
            CreditTo = CreditToPicker.SelectedDate,
            SearchText = SearchTextBox.Text.Trim()
        };
    }

    private void PaymentQueueGrid_OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (PaymentQueueGrid.SelectedItem is PaymentQueueRow row)
        {
            ViewPaymentRequested?.Invoke(this, row);
        }
    }

    private void RowActionButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.DataContext is not PaymentQueueRow row)
        {
            return;
        }

        var action = button.Tag?.ToString() ?? string.Empty;
        switch (action)
        {
            case "view":
                ViewPaymentRequested?.Invoke(this, row);
                break;
            case "approve":
                ApprovePaymentRequested?.Invoke(this, row);
                break;
            case "reject":
                RejectPaymentRequested?.Invoke(this, row);
                break;
        }
    }
}
