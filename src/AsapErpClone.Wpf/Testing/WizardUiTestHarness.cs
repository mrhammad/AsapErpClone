using System.Collections;
using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using AsapErpClone.Wpf.Views;

namespace AsapErpClone.Wpf.Testing;

public static class WizardUiTestHarness
{
    public static bool LastDialogResult { get; private set; }

    public static void EnsureApplication()
    {
        if (Application.Current is not null)
        {
            return;
        }

        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown
        };
        app.Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/AsapErpClone.Wpf;component/Themes/ApplicationTheme.xaml", UriKind.Relative)
        });
    }

    public static T RunOnUiThread<T>(Func<T> action)
    {
        EnsureApplication();
        if (Application.Current!.Dispatcher.CheckAccess())
        {
            return action();
        }

        return Application.Current.Dispatcher.Invoke(action);
    }

    public static void RunOnUiThread(Action action) =>
        RunOnUiThread(() =>
        {
            action();
            return true;
        });

    public static bool InvokeWizardSave(Window wizard)
    {
        return RunOnUiThread(() =>
        {
            var method = wizard.GetType().GetMethod(
                "SaveButton_OnClick",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (method is null)
            {
                throw new InvalidOperationException($"SaveButton_OnClick not found on {wizard.GetType().Name}.");
            }

            try
            {
                ModelessDialogRunner.EnableUnattendedClose(wizard);
                method.Invoke(wizard, [wizard, new RoutedEventArgs(Button.ClickEvent)]);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                throw ex.InnerException;
            }

            LastDialogResult = ModelessDialogRunner.GetResult(wizard) == true || wizard.DialogResult == true;
            return LastDialogResult || HasPopulatedValues(wizard);
        });
    }

    public static void SetComboText(ComboBox comboBox, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in comboBox.Items)
        {
            var text = item switch
            {
                ComboBoxItem comboBoxItem => comboBoxItem.Content?.ToString(),
                _ => item?.ToString()
            };

            if (text is not null && text.Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }

        if (comboBox.ItemsSource is null)
        {
            comboBox.Text = value;
        }
    }

    public static void InjectDocumentLines(object wizard, IReadOnlyList<DocumentLine> lines)
    {
        var field = wizard.GetType().GetField("_lines", BindingFlags.Instance | BindingFlags.NonPublic);
        if (field is null)
        {
            throw new InvalidOperationException($"_lines field not found on {wizard.GetType().Name}.");
        }

        if (field.FieldType == typeof(List<DocumentLine>))
        {
            field.SetValue(wizard, lines.ToList());
        }
        else if (typeof(IList).IsAssignableFrom(field.FieldType))
        {
            var collection = Activator.CreateInstance(field.FieldType);
            if (collection is IList list)
            {
                foreach (var line in lines)
                {
                    list.Add(line);
                }

                field.SetValue(wizard, collection);
            }
        }
        else
        {
            throw new InvalidOperationException($"Unsupported _lines type {field.FieldType.Name}.");
        }

        foreach (var methodName in new[]
                 {
                     "RefreshPurchaseOrderItemsGrid",
                     "RefreshPurchaseItemsGrid",
                     "RefreshSalesOrderItemsGrid",
                     "RefreshInvoiceItemsGrid",
                     "UpdateLineSummary",
                     "RecalculateTotals",
                     "UpdateAvailableQuantities",
                     "RefreshLineTaxRates"
                 })
        {
            InvokeParameterless(wizard, methodName);
        }
    }

    public static void InjectStockAdjustmentLines(object wizard, IReadOnlyList<StockAdjustmentLine> lines)
    {
        SetPrivateField(wizard, "_lines", lines.ToList());
        InvokeParameterless(wizard, "RefreshGrid");
        InvokeParameterless(wizard, "UpdateLineSummary");
    }

    public static void InjectStockTransferLines(object wizard, IReadOnlyList<StockTransferLine> lines)
    {
        SetPrivateField(wizard, "_lines", lines.ToList());
        InvokeParameterless(wizard, "RefreshGrid");
        InvokeParameterless(wizard, "UpdateLineSummary");
    }

    public static DocumentLine CreateDocumentLine(
        string documentNo,
        int lineNo,
        string sku,
        string productName,
        decimal quantity,
        decimal unitPrice,
        decimal unitCost,
        string? warehouse = null) =>
        new()
        {
            DocumentNo = documentNo,
            LineNo = lineNo,
            Sku = sku,
            ProductName = productName,
            Quantity = quantity,
            UnitPrice = unitPrice,
            UnitCost = unitCost,
            Warehouse = warehouse ?? string.Empty,
            ConversionFactor = 1
        };

    public static Dictionary<string, string> BuildContactInitialValues(string marker, string contactType)
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["contactType"] = contactType,
            ["businessType"] = "Individual",
            ["firstName"] = "Wizard",
            ["lastName"] = marker,
            ["contactName"] = $"Wizard {marker}",
            ["status"] = "Active",
            ["country"] = "Pakistan",
            ["opening"] = "0.00",
            ["paymentTermDays"] = "0",
            ["creditLimit"] = "0.00",
            ["discountPercent"] = "0.00",
            ["isTaxFiler"] = "true"
        };
    }

    public static void ConfigurePurchaseOrderCreate(
        PurchaseOrderWizardWindow wizard,
        string poNo,
        string supplier,
        string location,
        DocumentLine line)
    {
        SetControlText(wizard, "PoNoTextBox", poNo);
        SetControlText(wizard, "SupplierComboBox", supplier, isCombo: true);
        SetControlText(wizard, "LocationComboBox", location, isCombo: true);
        line.DocumentNo = poNo;
        InjectDocumentLines(wizard, [line]);
    }

    public static void ConfigurePurchaseCreate(
        PurchaseWizardWindow wizard,
        string purchaseNo,
        string supplier,
        string location,
        DocumentLine line)
    {
        SetControlText(wizard, "PurchaseNoTextBox", purchaseNo);
        SetControlText(wizard, "SupplierComboBox", supplier, isCombo: true);
        SetControlText(wizard, "LocationComboBox", location, isCombo: true);
        line.DocumentNo = purchaseNo;
        InjectDocumentLines(wizard, [line]);
    }

    public static void ConfigureSalesOrderCreate(
        SalesOrderWizardWindow wizard,
        string orderNo,
        string customer,
        string location,
        DocumentLine line)
    {
        SetControlText(wizard, "OrderNoTextBox", orderNo);
        SetControlText(wizard, "CustomerComboBox", customer, isCombo: true);
        SetControlText(wizard, "LocationComboBox", location, isCombo: true);
        line.DocumentNo = orderNo;
        InjectDocumentLines(wizard, [line]);
    }

    public static void ConfigureSalesInvoiceCreate(
        SalesWizardWindow wizard,
        string invoiceNo,
        string customer,
        string location,
        DocumentLine line)
    {
        SetControlText(wizard, "InvoiceNoTextBox", invoiceNo);
        SetControlText(wizard, "CustomerComboBox", customer, isCombo: true);
        SetControlText(wizard, "LocationComboBox", location, isCombo: true);
        line.DocumentNo = invoiceNo;
        line.Warehouse = location;
        InjectDocumentLines(wizard, [line]);
    }

    private static void SetControlText(object target, string controlName, string value, bool isCombo = false)
    {
        var field = target.GetType().GetField(controlName, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (field?.GetValue(target) is not Control control)
        {
            throw new InvalidOperationException($"Control '{controlName}' not found on {target.GetType().Name}.");
        }

        if (isCombo && control is ComboBox comboBox)
        {
            SetComboText(comboBox, value);
            return;
        }

        if (control is TextBox textBox)
        {
            textBox.Text = value;
        }
    }

    private static bool HasPopulatedValues(Window wizard)
    {
        var valuesProperty = wizard.GetType().GetProperty("Values", BindingFlags.Instance | BindingFlags.Public);
        if (valuesProperty?.GetValue(wizard) is not IDictionary values || values.Count == 0)
        {
            return false;
        }

        foreach (DictionaryEntry entry in values)
        {
            if (entry.Value is string text && !string.IsNullOrWhiteSpace(text))
            {
                return true;
            }
        }

        return false;
    }

    private static object? InvokeParameterless(object target, string methodName)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        return method?.Invoke(target, null);
    }

    private static void SetPrivateField(object target, string fieldName, object? value)
    {
        var field = target.GetType().GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        if (field is null)
        {
            throw new InvalidOperationException($"Field '{fieldName}' not found on {target.GetType().Name}.");
        }

        field.SetValue(target, value);
    }
}
