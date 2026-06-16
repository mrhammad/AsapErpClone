using System.Globalization;
using System.Windows;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Views;

public partial class PaymentSupervisionDetailWindow : Window
{
    private readonly PaymentSupervisionDetailContext _context;

    public PaymentSupervisionDetailWindow(PaymentSupervisionDetailContext context)
    {
        _context = context;
        InitializeComponent();
        BindContext();
    }

    public bool ApproveRequested { get; private set; }

    public bool RejectRequested { get; private set; }

    public DocumentPaymentRecord Payment => _context.Payment;

    public event EventHandler? ViewDocumentRequested;

    private void BindContext()
    {
        var payment = _context.Payment;
        var isPending = payment.Status.Equals("Pending", StringComparison.OrdinalIgnoreCase);

        PendingBanner.Visibility = isPending ? Visibility.Visible : Visibility.Collapsed;
        PendingBannerText.Text = isPending
            ? "Awaiting Approval - This payment request is pending supervisor approval."
            : string.Empty;
        StatusBadgeText.Text = payment.Status.ToUpperInvariant();

        PaymentReferenceText.Text = payment.PaymentId;
        DocumentTypeBadgeText.Text = _context.DocumentTypeBadge;
        PaymentAmountText.Text = $"Rs. {payment.Amount:0.00}";
        NetAmountText.Text = $"Rs. {_context.NetAmount:0.00}";

        DocumentNoText.Text = payment.DocumentNo;
        ContactText.Text = payment.PartyName;
        PaymentDateText.Text = payment.PaymentDate.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture);
        PaymentAccountText.Text = string.IsNullOrWhiteSpace(payment.PaymentAccount) ? "—" : payment.PaymentAccount;
        PaymentMethodText.Text = string.IsNullOrWhiteSpace(payment.PaymentMethod) ? "—" : payment.PaymentMethod;
        CreditDateText.Text = payment.ChequeExpectedCreditDate?.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture)
            ?? payment.CreditDate?.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture)
            ?? "—";
        RecordedAtText.Text = payment.RecordedAt.ToString("dd MMM, yyyy HH:mm", CultureInfo.InvariantCulture);

        ChequeDetailsPanel.BindPayment(payment);

        SidebarDocumentNoText.Text = payment.DocumentNo;
        SidebarDocumentDateText.Text = _context.DocumentDateDisplay;
        DocumentTotalText.Text = $"Rs. {_context.DocumentTotal:0.00}";
        PaidAmountText.Text = $"Rs. {_context.PaidAmount:0.00}";
        BalanceDueText.Text = $"Rs. {_context.BalanceDue:0.00}";
        ViewDocumentButton.Content = payment.DocumentType.Equals("Sale", StringComparison.OrdinalIgnoreCase)
            ? "View Invoice"
            : payment.DocumentType.Equals("ContactOpening", StringComparison.OrdinalIgnoreCase)
                ? "View Customer"
                : "View Purchase";

        QuickReferenceText.Text = payment.PaymentId;
        QuickStatusText.Text = payment.Status.ToUpperInvariant();
        QuickNotesText.Text = string.IsNullOrWhiteSpace(payment.Notes) ? "—" : payment.Notes;

        ApproveButton.Visibility = isPending ? Visibility.Visible : Visibility.Collapsed;
        RejectButton.Visibility = isPending ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ViewDocumentButton_OnClick(object sender, RoutedEventArgs e) =>
        ViewDocumentRequested?.Invoke(this, EventArgs.Empty);

    private void ApproveButton_OnClick(object sender, RoutedEventArgs e)
    {
        ApproveRequested = true;
        DialogResult = true;
        Close();
    }

    private void RejectButton_OnClick(object sender, RoutedEventArgs e)
    {
        RejectRequested = true;
        DialogResult = true;
        Close();
    }

    private void BackButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
