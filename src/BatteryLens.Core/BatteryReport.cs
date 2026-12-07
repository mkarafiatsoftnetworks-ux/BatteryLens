using System.Globalization;
using System.Net;
using System.Text;

namespace BatteryLens.Core;

/// <summary>One field of the side-by-side comparison: one value per battery.</summary>
public sealed record ComparisonRow(string Key, string Group, string Label, IReadOnlyList<string> Values, bool Differs);

/// <summary>File formats offered by Save report.</summary>
public enum ReportFormat
{
    Text,
    Csv,
    Html,
}

/// <summary>
/// Report files, the comparison table and the short explanations shown as tooltips.
/// Shares its wording with <see cref="BatteryDetails"/> so the screen, the clipboard and the
/// saved report always say the same thing.
/// </summary>
public static class BatteryReport
{
    /// <summary>Rows that only repeat the header; hidden on screen, kept in copied and saved text.</summary>
    public static bool IsHeaderRow(string key) => key is "label" or "name";

    /// <summary>A one- or two-sentence explanation of a field, or null when it needs none.</summary>
    public static string? Explain(string key) => key switch
    {
        "health" => "Full-charge capacity divided by design capacity. 80 % and up is Good, 75 to 80 % is Fair, below 75 % means the battery needs to be replaced. These limits are BatteryLens's rule, not a manufacturer standard.",
        "wear" => "How much of the original capacity the battery has lost: 100 % minus battery health.",
        "advice" => "A plain-language reading of the health figure, using the Good, Fair and Replace limits.",
        "cycles" => "How many full charge-discharge cycles the battery has counted. Some batteries do not keep a counter.",
        "design" => "The capacity the battery was built to hold when new, as reported by the battery.",
        "full" => "What the battery holds today when fully charged. It shrinks as the battery wears.",
        "charge" => "Remaining capacity divided by full-charge capacity.",
        "remaining" => "Energy left in the battery right now.",
        "rate" => "Power flowing into the battery (charging) or out of it (discharging).",
        "voltage" => "Battery terminal voltage right now.",
        "timeToEmpty" or "timeToFull" or "timeToLow" => "An estimate. It assumes the current charge or discharge rate stays the same.",
        "lowThreshold" => "The level at which the manufacturer suggests a low-battery warning.",
        "criticalThreshold" => "The level at which the manufacturer suggests a critical-battery warning.",
        "deviceId" => "The Windows device path of this battery. It tells two packs with the same name apart.",
        _ => null,
    };

    /// <summary>
    /// The detail rows of every battery, aligned by field. <see cref="ComparisonRow.Differs"/> is
    /// true when the batteries report different values for an identity or condition field.
    /// Live readings always differ over time, so they are never flagged.
    /// </summary>
    public static IReadOnlyList<ComparisonRow> Compare(IReadOnlyList<BatteryState> batteries, IFormatProvider? provider = null)
    {
        if (batteries.Count == 0) return [];
        var built = batteries.Select(b => BatteryDetails.Build(b, provider)).ToList();
        var result = new List<ComparisonRow>();
        foreach (var row in built[0])
        {
            if (row.Key == "label") continue;
            var values = built.Select(rows => rows.FirstOrDefault(r => r.Key == row.Key)?.Value ?? BatteryDetails.Unavailable).ToList();
            var differs = !row.IsLive && values.Distinct(StringComparer.Ordinal).Count() > 1;
            result.Add(new ComparisonRow(row.Key, row.Group, row.Label, values, differs));
        }
        return result;
    }

    /// <summary>A report covering every battery, for attaching to a repair ticket.</summary>
    public static string Create(
        IReadOnlyList<BatteryState> batteries,
        string systemCharge,
        bool simulated,
        DateTimeOffset createdAt,
        ReportFormat format,
        IFormatProvider? provider = null) => format switch
        {
            ReportFormat.Csv => Csv(batteries, provider),
            ReportFormat.Html => Html(batteries, systemCharge, simulated, createdAt, provider),
            _ => Text(batteries, systemCharge, simulated, createdAt, provider),
        };

    private static string Stamp(DateTimeOffset t) => t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static string Text(IReadOnlyList<BatteryState> batteries, string systemCharge, bool simulated, DateTimeOffset createdAt, IFormatProvider? provider)
    {
        var sb = new StringBuilder();
        sb.AppendLine("BatteryLens battery report");
        sb.Append("Created: ").AppendLine(Stamp(createdAt));
        sb.Append("Batteries found: ").AppendLine(batteries.Count.ToString(CultureInfo.InvariantCulture));
        sb.Append("Windows overall charge (all batteries): ").AppendLine(systemCharge);
        if (simulated) sb.AppendLine("SIMULATED DATA: these are not readings from a real battery.");
        foreach (var b in batteries)
        {
            sb.AppendLine().AppendLine(new string('=', 60));
            sb.Append(BatteryDetails.ToPlainText(b, batteries.Count, simulated, provider));
        }
        if (batteries.Count == 0) sb.AppendLine().AppendLine("No internal battery found.");
        return sb.ToString();
    }

    private static string Csv(IReadOnlyList<BatteryState> batteries, IFormatProvider? provider)
    {
        // A cell that starts with = + - @ (such as "-9,800 mW") can be run as a formula by Excel
        // and similar apps; a leading apostrophe makes it plain text.
        static string Q(string s)
        {
            if (s.Length > 0 && s[0] is '=' or '+' or '-' or '@' or '\t' or '\r') s = "'" + s;
            return "\"" + s.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }
        var sb = new StringBuilder();
        sb.AppendLine("Battery,Group,Field,Value");
        foreach (var b in batteries)
            foreach (var row in BatteryDetails.Build(b, provider))
                sb.Append(Q(b.Label)).Append(',').Append(Q(row.Group)).Append(',').Append(Q(row.Label)).Append(',').AppendLine(Q(row.Value));
        return sb.ToString();
    }

    private static string Html(IReadOnlyList<BatteryState> batteries, string systemCharge, bool simulated, DateTimeOffset createdAt, IFormatProvider? provider)
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        var sb = new StringBuilder();
        sb.AppendLine("<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>BatteryLens battery report</title>");
        sb.AppendLine("<style>body{font:14px/1.4 'Segoe UI',sans-serif;color:#2e3440;margin:32px;max-width:900px}h1{font-size:22px}h2{font-size:17px;margin-top:28px;border-bottom:2px solid #2e3440;padding-bottom:4px}"
            + "table{border-collapse:collapse;width:100%}th{text-align:left;color:#5e81ac;font-size:12px;padding:10px 0 4px}td{padding:4px 12px 4px 0;border-bottom:1px solid #e5e9f0;vertical-align:top}"
            + "td:first-child{color:#4c566a;width:260px}.sim{background:#ebcb8b33;border:1px solid #ebcb8b;padding:8px 12px}</style></head><body>");
        sb.Append("<h1>BatteryLens battery report</h1><p>Created ").Append(E(Stamp(createdAt))).Append(" · ")
          .Append(batteries.Count.ToString(CultureInfo.InvariantCulture)).Append(" batteries found · Windows overall charge (all batteries): ")
          .Append(E(systemCharge)).AppendLine("</p>");
        if (simulated) sb.AppendLine("<p class=\"sim\"><b>Simulated data.</b> These are not readings from a real battery.</p>");
        foreach (var b in batteries)
        {
            var summary = BatteryDetails.Summarize(b, provider);
            sb.Append("<h2>").Append(E(b.Label)).Append(" of ").Append(batteries.Count.ToString(CultureInfo.InvariantCulture));
            if (b.Reading is not null) sb.Append(": ").Append(E(summary.Name));
            sb.AppendLine("</h2>");
            if (b.IsStale) sb.AppendLine("<p class=\"sim\"><b>Stale:</b> this battery did not answer the latest refresh.</p>");
            sb.AppendLine("<table>");
            string? group = null;
            foreach (var row in BatteryDetails.Build(b, provider))
            {
                if (row.Group != group)
                {
                    group = row.Group;
                    sb.Append("<tr><th colspan=\"2\">").Append(E(group)).AppendLine("</th></tr>");
                }
                sb.Append("<tr><td>").Append(E(row.Label)).Append("</td><td>").Append(E(row.Value)).AppendLine("</td></tr>");
            }
            sb.AppendLine("</table>");
        }
        if (batteries.Count == 0) sb.AppendLine("<p>No internal battery found.</p>");
        sb.AppendLine("</body></html>");
        return sb.ToString();
    }
}
