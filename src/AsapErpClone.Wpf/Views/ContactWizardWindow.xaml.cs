using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class ContactWizardWindow : Window
{
    private readonly ContactLedgerService _ledgerService;
    private readonly SalesPersonLookupService _salesPersonLookup;
    private readonly bool _isEditMode;
    private int _currentStep;

    public ContactWizardWindow(bool isEditMode, IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        var recordStore = new JsonRecordStore("AsapErpClone");
        var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _ledgerService = new ContactLedgerService(recordStore, schemaCatalog);
        _salesPersonLookup = new SalesPersonLookupService(recordStore, schemaCatalog);
        HeaderTitleText.Text = isEditMode ? "Contacts Edit" : "Contacts Create";
        SaveButton.Content = isEditMode ? "Update" : "Save Contact";

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        ApplyContactTypeLock();
        UpdateStepVisuals();
    }

    private void ApplyContactTypeLock()
    {
        // Once a contact has been saved with a type, keep Contact Type read-only on edit/open.
        var hasSavedType = !string.IsNullOrWhiteSpace(GetComboValue(ContactTypeCombo));
        ContactTypeCombo.IsEnabled = !(_isEditMode && hasSavedType);
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void ApplyDefaults()
    {
        ContactTypeCombo.SelectedIndex = 0;
        BusinessTypeCombo.SelectedIndex = 0;
        StatusCombo.SelectedIndex = 0;
        CountryTextBox.Text = "Pakistan";
        PaymentTermTextBox.Text = "0";
        OpeningBalanceTextBox.Text = "0.00";
        CreditLimitTextBox.Text = "0.00";
        DiscountTextBox.Text = "0.00";
        IsTaxFilerCheckBox.IsChecked = true;
        BindClientManager(string.Empty);
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        SelectComboValue(ContactTypeCombo, GetValue(values, "contactType"));
        SelectComboValue(BusinessTypeCombo, GetValue(values, "businessType"));
        SelectComboValue(TitleCombo, GetValue(values, "title"));
        BusinessNameTextBox.Text = GetValue(values, "businessName");
        FirstNameTextBox.Text = GetValue(values, "firstName");
        LastNameTextBox.Text = GetValue(values, "lastName");
        EmailTextBox.Text = GetValue(values, "email");
        MobileTextBox.Text = GetValue(values, "mobile");
        PhoneTextBox.Text = GetValue(values, "phone");
        AccountNumberTextBox.Text = GetValue(values, "accountNumber");
        WebsiteTextBox.Text = GetValue(values, "website");

        BillingAddressTextBox.Text = GetValue(values, "billingAddress");
        CityTextBox.Text = GetValue(values, "city");
        ProvinceTextBox.Text = GetValue(values, "province");
        PostalCodeTextBox.Text = GetValue(values, "postalCode");
        CountryTextBox.Text = GetValue(values, "country", "Pakistan");

        CnicTextBox.Text = GetValue(values, "cnic");
        NtnTextBox.Text = GetValue(values, "ntnNumber");
        GstTextBox.Text = GetValue(values, "gstNumber");
        IsTaxFilerCheckBox.IsChecked = ParseBool(GetValue(values, "isTaxFiler"), true);

        OpeningBalanceTextBox.Text = GetValue(values, "opening", "0.00");
        UpdateOutstandingOpeningHint(values);
        PaymentTermTextBox.Text = GetValue(values, "paymentTermDays", "0");
        CreditLimitTextBox.Text = GetValue(values, "creditLimit", "0.00");
        DiscountTextBox.Text = GetValue(values, "discountPercent", "0.00");
        BindClientManager(GetValue(values, "clientManager", GetValue(values, "manager")));

        NotesTextBox.Text = GetValue(values, "notes");
        SelectComboValue(StatusCombo, GetValue(values, "status", "Active"));
    }

    private void UpdateOutstandingOpeningHint(IDictionary<string, string> values)
    {
        if (!_isEditMode ||
            !ContactOpeningBalanceService.SupportsOpeningPayment(GetValue(values, "contactType")))
        {
            OutstandingOpeningText.Visibility = Visibility.Collapsed;
            return;
        }

        var paymentStore = new DocumentPaymentStore();
        var openingService = new ContactOpeningBalanceService(paymentStore);
        var nullableValues = values.ToDictionary(
            pair => pair.Key,
            pair => (string?)pair.Value,
            StringComparer.OrdinalIgnoreCase);
        var original = ContactOpeningBalanceService.GetReceivableOpening(nullableValues);
        var outstanding = openingService.GetOutstandingOpening(nullableValues);
        if (original <= 0 || outstanding >= original)
        {
            OutstandingOpeningText.Visibility = Visibility.Collapsed;
            return;
        }

        OutstandingOpeningText.Text = outstanding <= 0
            ? "Outstanding opening: 0.00 (fully received)"
            : $"Outstanding opening: {outstanding:0.00}";
        OutstandingOpeningText.Visibility = Visibility.Visible;
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
    {
        return values.TryGetValue(key, out var value) ? value ?? fallback : fallback;
    }

    private static bool ParseBool(string value, bool fallback)
    {
        return bool.TryParse(value, out var parsed) ? parsed : fallback;
    }

    private static void SelectComboValue(ComboBox comboBox, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in comboBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }
    }

    private void StepButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag || !int.TryParse(tag, out var index))
        {
            return;
        }

        _currentStep = Math.Clamp(index, 0, 4);
        UpdateStepVisuals();
    }

    private void PreviousButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentStep == 0)
        {
            return;
        }

        _currentStep--;
        UpdateStepVisuals();
    }

    private void NextButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentStep >= 4)
        {
            return;
        }

        _currentStep++;
        UpdateStepVisuals();
    }

    private void UpdateStepVisuals()
    {
        BasicPanel.Visibility = _currentStep == 0 ? Visibility.Visible : Visibility.Collapsed;
        AddressPanel.Visibility = _currentStep == 1 ? Visibility.Visible : Visibility.Collapsed;
        TaxPanel.Visibility = _currentStep == 2 ? Visibility.Visible : Visibility.Collapsed;
        FinancialPanel.Visibility = _currentStep == 3 ? Visibility.Visible : Visibility.Collapsed;
        OtherPanel.Visibility = _currentStep == 4 ? Visibility.Visible : Visibility.Collapsed;

        PreviousButton.IsEnabled = _currentStep > 0;
        NextButton.IsEnabled = _currentStep < 4;
        NextButton.Visibility = _currentStep < 4 ? Visibility.Visible : Visibility.Collapsed;

        ApplyStepButtonStyle(StepBasicButton, _currentStep == 0);
        ApplyStepButtonStyle(StepAddressButton, _currentStep == 1);
        ApplyStepButtonStyle(StepTaxButton, _currentStep == 2);
        ApplyStepButtonStyle(StepFinancialButton, _currentStep == 3);
        ApplyStepButtonStyle(StepOtherButton, _currentStep == 4);
    }

    private static void ApplyStepButtonStyle(Button button, bool isActive)
    {
        if (isActive)
        {
            button.Background = new SolidColorBrush(Color.FromRgb(37, 99, 235));
            button.Foreground = Brushes.White;
            button.BorderBrush = new SolidColorBrush(Color.FromRgb(29, 78, 216));
        }
        else
        {
            button.Background = new SolidColorBrush(Color.FromRgb(241, 245, 249));
            button.Foreground = new SolidColorBrush(Color.FromRgb(30, 41, 59));
            button.BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225));
        }
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var contactType = GetComboValue(ContactTypeCombo);
        var businessType = GetComboValue(BusinessTypeCombo);
        var businessName = BusinessNameTextBox.Text.Trim();
        var firstName = FirstNameTextBox.Text.Trim();
        var lastName = LastNameTextBox.Text.Trim();
        var status = GetComboValue(StatusCombo);

        if (string.IsNullOrWhiteSpace(contactType))
        {
            MessageBox.Show(this, "Contact Type is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            _currentStep = 0;
            UpdateStepVisuals();
            return;
        }

        if (string.IsNullOrWhiteSpace(businessType))
        {
            MessageBox.Show(this, "Business Type is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            _currentStep = 0;
            UpdateStepVisuals();
            return;
        }

        if (businessType.Equals("Business", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(businessName))
        {
            MessageBox.Show(this, "Business Name is required for Business contacts.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            _currentStep = 0;
            UpdateStepVisuals();
            return;
        }

        if (string.IsNullOrWhiteSpace(firstName) && string.IsNullOrWhiteSpace(businessName))
        {
            MessageBox.Show(this, "First Name or Business Name is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            _currentStep = 0;
            UpdateStepVisuals();
            return;
        }

        if (string.IsNullOrWhiteSpace(status))
        {
            MessageBox.Show(this, "Status is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            _currentStep = 4;
            UpdateStepVisuals();
            return;
        }

        Values["contactType"] = contactType;
        Values["businessType"] = businessType;
        Values["title"] = GetComboValue(TitleCombo);
        Values["businessName"] = businessName;
        Values["firstName"] = firstName;
        Values["lastName"] = lastName;
        var personName = $"{firstName} {lastName}".Trim();
        var resolvedName = !string.IsNullOrWhiteSpace(personName)
            ? personName
            : businessName;
        Values["contactName"] = string.IsNullOrWhiteSpace(resolvedName) ? "Unnamed Contact" : resolvedName;
        Values["email"] = EmailTextBox.Text.Trim();
        Values["mobile"] = MobileTextBox.Text.Trim();
        Values["phone"] = PhoneTextBox.Text.Trim();
        Values["accountNumber"] = AccountNumberTextBox.Text.Trim();
        Values["website"] = WebsiteTextBox.Text.Trim();

        Values["billingAddress"] = BillingAddressTextBox.Text.Trim();
        Values["city"] = CityTextBox.Text.Trim();
        Values["province"] = ProvinceTextBox.Text.Trim();
        Values["postalCode"] = PostalCodeTextBox.Text.Trim();
        Values["country"] = CountryTextBox.Text.Trim();

        Values["cnic"] = CnicTextBox.Text.Trim();
        Values["ntnNumber"] = NtnTextBox.Text.Trim();
        Values["gstNumber"] = GstTextBox.Text.Trim();
        Values["isTaxFiler"] = (IsTaxFilerCheckBox.IsChecked == true).ToString().ToLowerInvariant();

        var opening = ParseDecimal(OpeningBalanceTextBox.Text, 0);
        var advance = ParseDecimal(Values.TryGetValue("advance", out var existingAdvance) ? existingAdvance : "0", 0);

        Values["opening"] = opening.ToString("0.00", CultureInfo.InvariantCulture);
        Values["advance"] = advance.ToString("0.00", CultureInfo.InvariantCulture);

        var ledgerValues = Values.ToDictionary(
            pair => pair.Key,
            pair => pair.Value ?? string.Empty,
            StringComparer.OrdinalIgnoreCase);
        var ledger = _ledgerService.Build(ledgerValues);
        Values["closing"] = $"{ledger.ClosingBalance.ToString("0.00", CultureInfo.InvariantCulture)} {ledger.ClosingSide}";
        Values["balance"] = ledger.SignedClosingBalance.ToString("0.00", CultureInfo.InvariantCulture);

        Values["paymentTermDays"] = ParseDecimal(PaymentTermTextBox.Text, 0).ToString("0", CultureInfo.InvariantCulture);
        Values["creditLimit"] = ParseDecimal(CreditLimitTextBox.Text, 0).ToString("0.00", CultureInfo.InvariantCulture);
        Values["discountPercent"] = ParseDecimal(DiscountTextBox.Text, 0).ToString("0.00", CultureInfo.InvariantCulture);
        var clientManager = ReadClientManagerValue();
        Values["clientManager"] = clientManager;
        Values["manager"] = clientManager;

        Values["filer"] = IsTaxFilerCheckBox.IsChecked == true ? "Filer" : "Non-Filer";
        Values["notes"] = NotesTextBox.Text.Trim();
        Values["status"] = status;

        if (_isEditMode)
        {
            Values["updatedOn"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        this.CloseWithResult(true);
    }

    private void BindClientManager(string selectedValue)
    {
        _salesPersonLookup.BindClientManagerComboBox(ClientManagerComboBox, selectedValue);
    }

    private string ReadClientManagerValue()
    {
        if (ClientManagerComboBox.SelectedItem is string selected && !string.IsNullOrWhiteSpace(selected))
        {
            return selected.Trim();
        }

        return ClientManagerComboBox.Text.Trim();
    }

    private static decimal ParseDecimal(string? text, decimal fallback)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : fallback;
    }

    private static string GetComboValue(ComboBox comboBox)
    {
        if (comboBox.SelectedItem is ComboBoxItem selected)
        {
            return selected.Content?.ToString()?.Trim() ?? string.Empty;
        }

        return comboBox.Text?.Trim() ?? string.Empty;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }
}
