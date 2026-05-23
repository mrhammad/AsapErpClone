using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Views;

public partial class RecordEditorWindow : Window
{
    private readonly ModuleSchema _schema;
    private readonly HashSet<string> _readOnlyFieldKeys;
    private readonly Dictionary<string, FrameworkElement> _inputControls = new(StringComparer.OrdinalIgnoreCase);

    public RecordEditorWindow(
        ModuleSchema schema,
        IDictionary<string, string>? initialValues = null,
        IEnumerable<string>? readOnlyFieldKeys = null)
    {
        InitializeComponent();
        _schema = schema;
        _readOnlyFieldKeys = readOnlyFieldKeys is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(readOnlyFieldKeys, StringComparer.OrdinalIgnoreCase);
        EditorTitleText.Text = schema.Title;
        BuildForm(initialValues ?? new Dictionary<string, string>());
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void BuildForm(IDictionary<string, string> initialValues)
    {
        FormPanel.Children.Clear();
        _inputControls.Clear();

        foreach (var field in _schema.Fields)
        {
            var wrapper = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };

            var title = new TextBlock
            {
                Text = field.Required ? $"{field.Label} *" : field.Label,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            };

            wrapper.Children.Add(title);

            var initialValue = initialValues.TryGetValue(field.Key, out var value)
                ? value
                : field.DefaultValue ?? string.Empty;

            var input = CreateInputControl(field, initialValue);
            if (_readOnlyFieldKeys.Contains(field.Key))
            {
                ApplyReadOnly(input);
            }

            _inputControls[field.Key] = input;
            wrapper.Children.Add(input);

            FormPanel.Children.Add(wrapper);
        }
    }

    private static void ApplyReadOnly(FrameworkElement input)
    {
        input.IsEnabled = false;
        if (input is TextBox textBox)
        {
            textBox.IsReadOnly = true;
        }
    }

    private static FrameworkElement CreateInputControl(FieldSchema field, string initialValue)
    {
        switch (field.Type.ToLowerInvariant())
        {
            case "enum":
                var combo = new ComboBox
                {
                    MinHeight = 32,
                    ItemsSource = field.Options ?? []
                };
                combo.Text = initialValue;
                if (!string.IsNullOrWhiteSpace(initialValue))
                {
                    combo.SelectedItem = initialValue;
                }

                return combo;

            case "bool":
                var check = new CheckBox();
                if (bool.TryParse(initialValue, out var boolValue))
                {
                    check.IsChecked = boolValue;
                }

                return check;

            case "date":
            case "datetime":
                var picker = new DatePicker { MinHeight = 32 };
                if (DateTime.TryParse(initialValue, out var dateValue))
                {
                    picker.SelectedDate = dateValue;
                }

                return picker;

            case "textarea":
                return new TextBox
                {
                    Text = initialValue,
                    MinHeight = 84,
                    TextWrapping = TextWrapping.Wrap,
                    AcceptsReturn = true,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                };

            default:
                return new TextBox
                {
                    Text = initialValue,
                    MinHeight = 32
                };
        }
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        Values.Clear();

        foreach (var field in _schema.Fields)
        {
            var value = ExtractValue(_inputControls[field.Key]);
            if (field.Required && string.IsNullOrWhiteSpace(value))
            {
                MessageBox.Show(
                    this,
                    $"'{field.Label}' is required.",
                    "Validation",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            Values[field.Key] = value;
        }

        DialogResult = true;
        Close();
    }

    private static string? ExtractValue(FrameworkElement control)
    {
        return control switch
        {
            TextBox textBox => textBox.Text,
            ComboBox comboBox => comboBox.SelectedItem?.ToString() ?? comboBox.Text,
            CheckBox checkBox => checkBox.IsChecked == true ? "true" : "false",
            DatePicker picker => picker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => string.Empty
        };
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
