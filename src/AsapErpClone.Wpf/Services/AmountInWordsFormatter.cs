using System.Text;

namespace AsapErpClone.Wpf.Services;

public static class AmountInWordsFormatter
{
    private static readonly string[] Ones =
    [
        "Zero", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine",
        "Ten", "Eleven", "Twelve", "Thirteen", "Fourteen", "Fifteen", "Sixteen", "Seventeen", "Eighteen", "Nineteen"
    ];

    private static readonly string[] Tens =
    [
        string.Empty, string.Empty, "Twenty", "Thirty", "Forty", "Fifty", "Sixty", "Seventy", "Eighty", "Ninety"
    ];

    public static string Format(decimal amount, string currencyCode)
    {
        var whole = (long)Math.Floor(Math.Abs(amount));
        var fraction = (int)Math.Round((Math.Abs(amount) - whole) * 100, MidpointRounding.AwayFromZero);
        if (fraction == 100)
        {
            whole += 1;
            fraction = 0;
        }

        var currencyName = ResolveCurrencyName(currencyCode);
        var builder = new StringBuilder();
        builder.Append(ToWords(whole));
        builder.Append(' ');
        builder.Append(currencyName);
        if (fraction > 0)
        {
            builder.Append(" and ");
            builder.Append(ToWords(fraction));
            builder.Append(' ');
            builder.Append(ResolveFractionName(currencyCode));
        }

        builder.Append(" Only");
        return builder.ToString();
    }

    private static string ResolveCurrencyName(string currencyCode) =>
        currencyCode.Trim().ToUpperInvariant() switch
        {
            "PKR" => "Rupees",
            "USD" => "Dollars",
            "BDT" => "Taka",
            "AED" => "Dirhams",
            "SAR" => "Riyals",
            "EUR" => "Euros",
            "GBP" => "Pounds",
            _ => "Rupees"
        };

    private static string ResolveFractionName(string currencyCode) =>
        currencyCode.Trim().ToUpperInvariant() switch
        {
            "PKR" => "Paisa",
            "USD" => "Cents",
            "BDT" => "Poisha",
            "AED" => "Fils",
            "SAR" => "Halalas",
            "EUR" => "Cents",
            "GBP" => "Pence",
            _ => "Paisa"
        };

    private static string ToWords(long number)
    {
        if (number == 0)
        {
            return Ones[0];
        }

        if (number < 0)
        {
            return $"Minus {ToWords(Math.Abs(number))}";
        }

        var parts = new List<string>();
        AppendScale(parts, ref number, 1_000_000_000, "Billion");
        AppendScale(parts, ref number, 1_000_000, "Million");
        AppendScale(parts, ref number, 1_000, "Thousand");
        AppendHundreds(parts, number);
        return string.Join(" ", parts);
    }

    private static void AppendScale(List<string> parts, ref long number, long scale, string label)
    {
        if (number < scale)
        {
            return;
        }

        var count = number / scale;
        number %= scale;
        parts.Add($"{ToWordsUnderThousand((int)count)} {label}");
    }

    private static void AppendHundreds(List<string> parts, long number)
    {
        if (number <= 0)
        {
            return;
        }

        parts.Add(ToWordsUnderThousand((int)number));
    }

    private static string ToWordsUnderThousand(int number)
    {
        var parts = new List<string>();
        if (number >= 100)
        {
            parts.Add($"{Ones[number / 100]} Hundred");
            number %= 100;
        }

        if (number >= 20)
        {
            parts.Add(Tens[number / 10]);
            number %= 10;
            if (number > 0)
            {
                parts[^1] = $"{parts[^1]}-{Ones[number]}";
            }
        }
        else if (number > 0)
        {
            parts.Add(Ones[number]);
        }

        return string.Join(" ", parts);
    }
}
