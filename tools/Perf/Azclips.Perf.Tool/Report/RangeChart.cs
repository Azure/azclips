// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Globalization;
using System.Text;
using Azclips.Perf.Tool.Model;
using static Azclips.Perf.Tool.Report.HtmlParts;

namespace Azclips.Perf.Tool.Report;

/// <summary>
/// An inline SVG of one extension's cases, slowest first: a bar from zero to the mean, a min–max
/// whisker and a median tick on a shared axis. Cases without statistics follow as labelled rows
/// with no marks, so they never read as a zero.
/// </summary>
internal static class RangeChart
{
    internal const double PlotWidth = 440;

    private const double RowHeight = 26;
    private const double Top = 10;
    private const double AxisHeight = 24;
    private const double ValueWidth = 100;
    private const double CharWidth = 6.5;

    private const string Ink = "#1f2328";
    private const string Muted = "#656d76";
    private const string Grid = "#d0d7de";
    private const string Bar = "#54aeff";
    private const string Median = "#0969da";
    private const string Warning = "#9a6700";

    /// <summary>Already-escaped SVG, or an empty string when no case has statistics.</summary>
    internal static string Render(IReadOnlyList<CaseRecord> cases)
    {
        var measured = cases
            .Where(c => c.Statistics is not null)
            .OrderByDescending(c => c.Statistics!.Mean)
            .ToArray();
        if (measured.Length == 0)
        {
            return "";
        }

        var rows = measured.Concat(cases.Where(c => c.Statistics is null)).ToArray();
        var ticks = Ticks(measured.Max(c => c.Statistics!.Max));
        var axisMax = ticks[^1];
        var labelWidth = Math.Clamp(rows.Max(c => c.DisplayName.Length) * CharWidth + 16, 120, 340);
        double X(double nanoseconds) => labelWidth + nanoseconds / axisMax * PlotWidth;

        var width = labelWidth + PlotWidth + ValueWidth;
        var plotBottom = Top + rows.Length * RowHeight;
        var height = plotBottom + AxisHeight;
        var svg = new StringBuilder()
            .Append($"<svg class=\"range\" viewBox=\"0 0 {N(width)} {N(height)}\" width=\"{N(width)}\" height=\"{N(height)}\" font-size=\"12\" ")
            .AppendLine("role=\"img\" aria-label=\"Mean, median and min–max per benchmark\">");

        foreach (var tick in ticks)
        {
            var x = N(X(tick));
            svg.AppendLine($"<line x1=\"{x}\" y1=\"{N(Top - 4)}\" x2=\"{x}\" y2=\"{N(plotBottom)}\" stroke=\"{Grid}\"/>")
                .AppendLine($"<text x=\"{x}\" y=\"{N(plotBottom + 16)}\" text-anchor=\"middle\" fill=\"{Muted}\">{E(Format.AxisDuration(tick, axisMax))}</text>");
        }

        for (var i = 0; i < rows.Length; i++)
        {
            var record = rows[i];
            var y = Top + i * RowHeight + RowHeight / 2;
            var color = record.Statistics is null ? Warning : Ink;
            svg.AppendLine($"<text x=\"{N(labelWidth - 10)}\" y=\"{N(y + 4)}\" text-anchor=\"end\" fill=\"{color}\">{E(record.DisplayName)}</text>");

            if (record.Statistics is not { } s)
            {
                svg.AppendLine($"<text x=\"{N(X(0) + 4)}\" y=\"{N(y + 4)}\" fill=\"{Warning}\" font-style=\"italic\">{E(RunReportWriter.OutcomeLabel(record.Outcome))}</text>");
                continue;
            }

            svg.AppendLine($"<g><title>{E(Tooltip(record.DisplayName, s))}</title>")
                .AppendLine($"<rect x=\"{N(X(0))}\" y=\"{N(y - 7)}\" width=\"{N(X(s.Mean) - X(0))}\" height=\"14\" fill=\"{Bar}\" fill-opacity=\".55\"/>")
                .AppendLine($"<line x1=\"{N(X(s.Min))}\" y1=\"{N(y)}\" x2=\"{N(X(s.Max))}\" y2=\"{N(y)}\" stroke=\"{Ink}\" stroke-width=\"1.3\"/>");
            foreach (var end in (double[])[s.Min, s.Max])
            {
                svg.AppendLine($"<line x1=\"{N(X(end))}\" y1=\"{N(y - 4)}\" x2=\"{N(X(end))}\" y2=\"{N(y + 4)}\" stroke=\"{Ink}\" stroke-width=\"1.3\"/>");
            }
            svg.AppendLine($"<line x1=\"{N(X(s.Median))}\" y1=\"{N(y - 9)}\" x2=\"{N(X(s.Median))}\" y2=\"{N(y + 9)}\" stroke=\"{Median}\" stroke-width=\"2.5\"/>")
                .AppendLine($"<text x=\"{N(labelWidth + PlotWidth + 8)}\" y=\"{N(y + 4)}\" fill=\"{Ink}\">{E(Format.Duration(s.Mean))}</text></g>");
        }

        return svg.Append("</svg>").ToString();
    }

    /// <summary>Evenly spaced ticks from zero, about five of them, with a 1, 2, 2.5 or 5 step; the last covers <paramref name="max"/>.</summary>
    internal static double[] Ticks(double max)
    {
        var raw = max / 5;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        var step = new[] { 1, 2, 2.5, 5, 10 }.Select(m => m * magnitude).First(s => s >= raw);
        var count = (int)Math.Ceiling(max / step - 1e-9);
        return Enumerable.Range(0, count + 1).Select(i => i * step).ToArray();
    }

    private static string Tooltip(string name, CaseStatistics s) =>
        $"{name}: mean {Format.Measurement(s)}, median {Format.Duration(s.Median)}, min {Format.Duration(s.Min)}, max {Format.Duration(s.Max)}";

    private static string N(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
