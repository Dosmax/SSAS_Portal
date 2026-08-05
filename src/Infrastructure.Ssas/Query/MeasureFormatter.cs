using System.Globalization;
using System.Text;

namespace SsasStudio.Infrastructure.Ssas.Query;

/// <summary>
/// Renders a typed measure value as display text using the measure's own model-defined
/// <c>FormatString</c> (VBA/Tabular custom numeric format syntax, e.g.
/// <c>\$#,0.00;(\$#,0.00);\$#,0.00</c>), falling back to a reasonable per-data-type
/// default when no format string is set. This is presentation only: it never affects the
/// typed <c>Raw</c> value carried alongside it, and it never touches DAX text.
///
/// Supports the common subset of the format-string grammar: up to three
/// positive;negative;zero sections, literal prefix/suffix text (including backslash-
/// escaped and double-quoted literals), thousands-grouping via a comma in the numeric
/// placeholder run, and a fixed decimal-place count from trailing 0/# placeholders. Full
/// custom-format parsing (scientific notation, custom date/time tokens beyond .NET's own
/// pattern letters, conditional colors) is not implemented; unrecognized sections fall
/// back to the same per-data-type default as an unset format string.
/// </summary>
public static class MeasureFormatter
{
    public static string Format(object? raw, string dataType, string? formatString)
    {
        if (raw is null)
        {
            return string.Empty;
        }

        if (!string.IsNullOrEmpty(formatString) && IsNumericDataType(dataType) && TryFormatNumeric(raw, formatString, out var formatted))
        {
            return formatted;
        }

        return DefaultFormat(raw, dataType);
    }

    private static bool IsNumericDataType(string dataType) => dataType is "int64" or "double" or "decimal";

    private static string DefaultFormat(object raw, string dataType) => dataType switch
    {
        "string" => raw.ToString() ?? string.Empty,
        "int64" => Convert.ToInt64(raw, CultureInfo.InvariantCulture).ToString("N0", CultureInfo.InvariantCulture),
        "double" => Convert.ToDouble(raw, CultureInfo.InvariantCulture).ToString("N2", CultureInfo.InvariantCulture),
        "decimal" => Convert.ToDecimal(raw, CultureInfo.InvariantCulture).ToString("N2", CultureInfo.InvariantCulture),
        "boolean" => Convert.ToBoolean(raw, CultureInfo.InvariantCulture) ? "True" : "False",
        "datetime" => FormatDateTime(Convert.ToDateTime(raw, CultureInfo.InvariantCulture)),
        _ => raw.ToString() ?? string.Empty
    };

    private static string FormatDateTime(DateTime value) =>
        value.TimeOfDay == TimeSpan.Zero
            ? value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static bool TryFormatNumeric(object raw, string formatString, out string formatted)
    {
        formatted = string.Empty;

        double value;
        try
        {
            value = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is InvalidCastException or FormatException or OverflowException)
        {
            return false;
        }

        var sections = formatString.Split(';');
        var sectionIndex = value < 0 && sections.Length > 1 ? 1
            : value == 0 && sections.Length > 2 ? 2
            : 0;

        if (sectionIndex >= sections.Length)
        {
            sectionIndex = 0;
        }

        if (!TryParseSection(sections[sectionIndex], out var prefix, out var suffix, out var groupThousands, out var decimalPlaces))
        {
            return false;
        }

        var magnitude = Math.Abs(value);
        var netFormat = (groupThousands ? "N" : "F") + decimalPlaces.ToString(CultureInfo.InvariantCulture);
        var numberText = magnitude.ToString(netFormat, CultureInfo.InvariantCulture);

        // A negative value with no dedicated negative section (sections.Length == 1)
        // still needs a sign; a dedicated negative section is expected to already encode
        // its own sign/parentheses as literal characters (handled via prefix/suffix).
        var sign = value < 0 && sections.Length == 1 ? "-" : string.Empty;

        formatted = prefix + sign + numberText + suffix;
        return true;
    }

    /// <summary>
    /// Splits one format-string section into a literal prefix, a literal suffix, whether
    /// the numeric placeholder run contains a thousands-grouping comma, and the number of
    /// forced decimal places (count of 0/# characters after the last '.'). Backslash-
    /// escaped characters and double-quoted literal runs are unescaped into the
    /// prefix/suffix text.
    /// </summary>
    private static bool TryParseSection(string section, out string prefix, out string suffix, out bool groupThousands, out int decimalPlaces)
    {
        prefix = string.Empty;
        suffix = string.Empty;
        groupThousands = false;
        decimalPlaces = 0;

        var literal = new StringBuilder();
        var numericRun = new StringBuilder();
        var suffixLiteral = new StringBuilder();
        var sawNumericPlaceholder = false;
        var i = 0;

        while (i < section.Length)
        {
            var c = section[i];

            if (c == '\\' && i + 1 < section.Length)
            {
                (sawNumericPlaceholder ? suffixLiteral : literal).Append(section[i + 1]);
                i += 2;
                continue;
            }

            if (c == '"')
            {
                var end = section.IndexOf('"', i + 1);
                if (end < 0)
                {
                    return false;
                }

                (sawNumericPlaceholder ? suffixLiteral : literal).Append(section, i + 1, end - i - 1);
                i = end + 1;
                continue;
            }

            if (c is '#' or '0' or ',' or '.')
            {
                sawNumericPlaceholder = true;
                numericRun.Append(c);
                i++;
                continue;
            }

            (sawNumericPlaceholder ? suffixLiteral : literal).Append(c);
            i++;
        }

        if (!sawNumericPlaceholder)
        {
            return false;
        }

        prefix = literal.ToString();
        suffix = suffixLiteral.ToString();
        groupThousands = numericRun.ToString().Contains(',');

        var dotIndex = numericRun.ToString().IndexOf('.');
        if (dotIndex >= 0)
        {
            decimalPlaces = numericRun.Length - dotIndex - 1;
        }

        return true;
    }
}
