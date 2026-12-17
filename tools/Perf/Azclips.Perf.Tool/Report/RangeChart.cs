// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.Globalization;
using System.Text;
using Azclips.Perf.Tool.Model;
using static Azclips.Perf.Tool.Report.HtmlParts;

namespace Azclips.Perf.Tool.Report;

/// <summary>An axis from zero to the last tick, in nanoseconds.</summary>
internal sealed record RangeScale(IReadOnlyList<double> Ticks)
{
    internal double Max => Ticks[^1];

    /// <summary>The position of <paramref name="nanoseconds"/> as a percentage of the axis.</summary>
    internal double Percent(double nanoseconds) => nanoseconds / Max * 100;
}

/// <summary>
/// The pieces of an extension's range column: a header axis and, per case, a glyph with a bar
/// from zero to the mean, a min–max whisker and a median tick. Cases share one scale so their
/// glyphs compare directly. A case without statistics gets its outcome instead, never a zero.
/// </summary>
internal static class RangeChart
{
    private const double Height = 22;
    private const string Ink = "#1f2328";
    private const string Grid = "#eaeef2";
    private const string Bar = "#54aeff";
    private const string Median = "#0969da";

    /// <summary>The shared scale for <paramref name="cases"/>, or <see langword="null"/> when none has statistics.</summary>
    internal static RangeScale? Scale(IEnumerable<CaseRecord> cases)
    {
        var maxima = cases.Where(c => c.Statistics is not null).Select(c => c.Statistics!.Max).ToArray();
        return maxima.Length == 0 ? null : new RangeScale(Ticks(maxima.Max()));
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

    /// <summary>Already-escaped HTML: the tick labels, positioned to line up with the glyphs below.</summary>
    internal static string Axis(RangeScale scale) =>
        "<span class=\"axis\">" +
        string.Concat(scale.Ticks.Select(t => $"<span style=\"left:{P(scale.Percent(t))}%\">{E(Format.AxisDuration(t, scale.Max))}</span>")) +
        "</span>";

    /// <summary>Already-escaped HTML: the case's glyph, or its outcome when it has no statistics.</summary>
    internal static string Glyph(CaseRecord record, RangeScale? scale)
    {
        if (record.Statistics is not { } s || scale is null)
        {
            return $"<span class=\"plot\">{Svg(scale, "")}<span class=\"outcome\">{E(RunReportWriter.OutcomeLabel(record.Outcome))}</span></span>";
        }

        var y = Height / 2;
        var marks = new StringBuilder()
            .Append($"<rect x=\"0\" y=\"{P(y - 6)}\" width=\"{P(scale.Percent(s.Mean))}\" height=\"12\" fill=\"{Bar}\" fill-opacity=\".55\"/>")
            .Append(Line(scale.Percent(s.Min), y, scale.Percent(s.Max), y, Ink, 1.3));
        foreach (var end in (double[])[s.Min, s.Max])
        {
            marks.Append(Line(scale.Percent(end), y - 4, scale.Percent(end), y + 4, Ink, 1.3));
        }
        marks.Append(Line(scale.Percent(s.Median), y - 8, scale.Percent(s.Median), y + 8, Median, 2.5));

        var tooltip = $"Mean {Format.Measurement(s)}, median {Format.Duration(s.Median)}, min {Format.Duration(s.Min)}, max {Format.Duration(s.Max)}";
        return $"<span class=\"plot\" title=\"{E(tooltip)}\">{Svg(scale, marks.ToString())}</span>";
    }

    // The viewBox is 100 wide so x is a percentage; non-scaling strokes keep lines crisp as it stretches.
    private static string Svg(RangeScale? scale, string marks)
    {
        var grid = scale is null
            ? ""
            : string.Concat(scale.Ticks.Select(t => Line(scale.Percent(t), 0, scale.Percent(t), Height, Grid, 1)));
        return $"<svg viewBox=\"0 0 100 {P(Height)}\" preserveAspectRatio=\"none\" aria-hidden=\"true\">{grid}{marks}</svg>";
    }

    private static string Line(double x1, double y1, double x2, double y2, string stroke, double width) =>
        $"<line x1=\"{P(x1)}\" y1=\"{P(y1)}\" x2=\"{P(x2)}\" y2=\"{P(y2)}\" stroke=\"{stroke}\" stroke-width=\"{P(width)}\" vector-effect=\"non-scaling-stroke\"/>";

    private static string P(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
