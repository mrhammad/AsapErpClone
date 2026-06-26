using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace AsapErpClone.Wpf.Models;

public sealed class ProductVariantRow : INotifyPropertyChanged
{
    private string _sizeType = "Standard";
    private string _variationTitle = "Standard";
    private string _color = string.Empty;
    private string _style = string.Empty;
    private string _sku = string.Empty;
    private decimal _costPrice;
    private decimal _salePrice;
    private bool _isActive = true;

    public string SizeType
    {
        get => _sizeType;
        set => SetField(ref _sizeType, value ?? string.Empty);
    }

    public string VariationTitle
    {
        get => _variationTitle;
        set => SetField(ref _variationTitle, value ?? string.Empty);
    }

    public string Color
    {
        get => _color;
        set => SetField(ref _color, value ?? string.Empty);
    }

    public string Style
    {
        get => _style;
        set => SetField(ref _style, value ?? string.Empty);
    }

    public string Sku
    {
        get => _sku;
        set => SetField(ref _sku, value ?? string.Empty);
    }

    public decimal CostPrice
    {
        get => _costPrice;
        set => SetField(ref _costPrice, value);
    }

    public decimal SalePrice
    {
        get => _salePrice;
        set => SetField(ref _salePrice, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetField(ref _isActive, value);
    }

    public static ProductVariantRow FromVariant(ProductVariant variant) =>
        new()
        {
            SizeType = variant.SizeType,
            VariationTitle = variant.VariationTitle,
            Color = variant.Color,
            Style = variant.Style,
            Sku = variant.Sku,
            CostPrice = variant.CostPrice,
            SalePrice = variant.SalePrice,
            IsActive = variant.IsActive
        };

    public ProductVariant ToVariant(string parentSku, int lineNo) =>
        new()
        {
            ParentSku = parentSku,
            LineNo = lineNo,
            SizeType = SizeType.Trim(),
            VariationTitle = VariationTitle.Trim(),
            Color = Color.Trim(),
            Style = Style.Trim(),
            Sku = Sku.Trim(),
            CostPrice = CostPrice,
            SalePrice = SalePrice,
            IsActive = IsActive
        };

    public event PropertyChangedEventHandler? PropertyChanged;

    private void SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
