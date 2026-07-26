using System.Data;
using System.Globalization;
using System.Reflection;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;
using AsapErpClone.Wpf.Testing;
using AsapErpClone.Wpf.Views;

namespace AdjRepro;

public static class UiRepro
{
    public static void Run(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        StockMovementLineStore movementLineStore,
        ErpWorkflowService workflowService)
    {
        WizardUiTestHarness.RunOnUiThread(() =>
        {
            WizardUiTestContext.SuppressInformationMessageBoxes = true;
            try
            {
                RunCore(store, catalog, movementLineStore, workflowService);
            }
            finally
            {
                WizardUiTestContext.SuppressInformationMessageBoxes = false;
            }
        });
    }

    private static void RunCore(
        JsonRecordStore store,
        ModuleSchemaCatalog catalog,
        StockMovementLineStore movementLineStore,
        ErpWorkflowService workflowService)
    {
        var adjustmentNo = $"ADJU-{DateTime.Now:HHmmss}";
        var defaults = new Dictionary<string, string>
        {
            ["adjustmentNo"] = adjustmentNo,
            ["adjustmentDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["location"] = "Outlet",
            ["adjustmentType"] = "Increase",
            ["postingStatus"] = "Draft"
        };

        var wizard = new StockAdjustmentWizardWindow(
            isEditMode: false,
            movementLineStore,
            workflowService,
            defaults);

        Console.WriteLine($"Product options loaded: {wizard.ProductOptions.Count}");
        foreach (var option in wizard.ProductOptions.Take(10))
        {
            Console.WriteLine($" - {option}");
        }

        // Simulate: user clicks Add Item
        Invoke(wizard, "AddItemButton_OnClick", wizard, new System.Windows.RoutedEventArgs(Button.ClickEvent));
        var lines = GetLines(wizard);
        Console.WriteLine($"Lines after Add Item: {lines.Count}");

        if (wizard.ProductOptions.Count == 0)
        {
            Console.WriteLine("UI RESULT: FAIL - no product options; user cannot pick a product.");
            wizard.Close();
            return;
        }

        // Simulate: user picks the first product in the row's combo box
        var productName = wizard.ProductOptions[0];
        InvokePrivate(wizard, "ApplyProductText", lines[0], productName);
        Console.WriteLine($"After product pick: product='{lines[0].ProductName}', sku='{lines[0].Sku}', currentQty={lines[0].CurrentQuantity}, adjustedQty={lines[0].AdjustedQuantity}");

        // Simulate: user types an increased quantity
        lines[0].AdjustedQuantity = lines[0].CurrentQuantity + 3;
        InvokePrivate(wizard, "RecalculateDifferences");
        Console.WriteLine($"After qty edit: adjustedQty={lines[0].AdjustedQuantity}, difference={lines[0].Difference}");

        // Simulate: user clicks Save Adjustment
        var saved = WizardUiTestHarness.InvokeWizardSave(wizard);
        Console.WriteLine($"Wizard save invoked; result={saved}, dialogResult={WizardUiTestHarness.LastDialogResult}");
        Console.WriteLine($"Values captured: {wizard.Values.Count}");
        foreach (var pair in wizard.Values)
        {
            Console.WriteLine($"   {pair.Key} = {pair.Value}");
        }

        // Check persisted state
        var storedLines = movementLineStore.LoadAdjustmentLines(adjustmentNo);
        Console.WriteLine($"Stored adjustment lines: {storedLines.Count}");

        var stockSchema = catalog.GetSchemaOrDefault("stock-levels", "Stock Levels");
        var stockTable = store.Load(stockSchema);
        foreach (DataRow row in stockTable.Rows)
        {
            if ((row["sku"]?.ToString() ?? "").Equals(lines[0].Sku, StringComparison.OrdinalIgnoreCase))
            {
                Console.WriteLine($"Stock now: {row["sku"]} @ {row["location"]} = {row["quantity"]}");
            }
        }

        // Cleanup: restore stock, remove lines
        movementLineStore.SaveAdjustmentLines(adjustmentNo, []);
        foreach (DataRow row in stockTable.Rows)
        {
            if ((row["sku"]?.ToString() ?? "").Equals(lines[0].Sku, StringComparison.OrdinalIgnoreCase) &&
                (row["location"]?.ToString() ?? "").Equals("Outlet", StringComparison.OrdinalIgnoreCase))
            {
                row["quantity"] = lines[0].CurrentQuantity.ToString("0.##", CultureInfo.InvariantCulture);
            }
        }
        store.Save(stockSchema, stockTable);
        Console.WriteLine("UI repro cleanup complete.");
    }

    private static List<StockAdjustmentLine> GetLines(StockAdjustmentWizardWindow wizard)
    {
        var field = typeof(StockAdjustmentWizardWindow).GetField("_lines", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return (List<StockAdjustmentLine>)field.GetValue(wizard)!;
    }

    private static void Invoke(object target, string methodName, params object?[] args)
    {
        var method = target.GetType().GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException($"{methodName} not found.");
        try
        {
            method.Invoke(target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            throw ex.InnerException;
        }
    }

    private static void InvokePrivate(object target, string methodName, params object?[] args) =>
        Invoke(target, methodName, args);
}
