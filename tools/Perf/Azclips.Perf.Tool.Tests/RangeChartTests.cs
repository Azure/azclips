// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Azclips.Perf.Tool.Model;
using Azclips.Perf.Tool.Report;
using static Azclips.Perf.Tool.Tests.TestRuns;

namespace Azclips.Perf.Tool.Tests;

public class RangeChartTests
{
    [Fact]
    public void Scale_RoundsTheAxisUpFromZeroToCoverTheLargestMax()
    {
        // Means of 10 and 2 ms; the largest max is 11 ms, so the axis runs 0–12.5 ms in 2.5 ms steps.
        var scale = RangeChart.Scale([Case("List", 10_000_000), Case("Get", 2_000_000), Case("Delete", null, CaseOutcome.Failed)]);

        Assert.NotNull(scale);
        Assert.Equal([0, 2.5e6, 5e6, 7.5e6, 10e6, 12.5e6], scale.Ticks);
        var axis = RangeChart.Axis(scale);
        Assert.Contains("<span style=\"left:0%\">0</span>", axis);
        Assert.Contains("<span style=\"left:20%\">2.5 ms</span>", axis);
        Assert.Contains("<span style=\"left:100%\">12.5 ms</span>", axis);
    }

    [Fact]
    public void Scale_WithoutStatistics_IsNull()
    {
        Assert.Null(RangeChart.Scale([Case("List", null, CaseOutcome.Failed)]));
    }

    [Fact]
    public void Glyph_DrawsTheMeanBarFromZeroOnTheSharedScale()
    {
        var scale = new RangeScale([0, 2.5e6, 5e6, 7.5e6, 10e6, 12.5e6]);

        var glyph = RangeChart.Glyph(Case("List", 10_000_000), scale);

        Assert.Contains("<rect x=\"0\" y=\"5\" width=\"80\"", glyph);
        Assert.Contains("title=\"Mean 10.00 ms ± 500.0 µs, median 10.00 ms, min 9.00 ms, max 11.00 ms\"", glyph);
    }

    [Fact]
    public void Glyph_WithoutStatistics_ShowsTheOutcomeInsteadOfMarks()
    {
        var glyph = RangeChart.Glyph(Case("List", null, CaseOutcome.NotRun), new RangeScale([0, 5e6]));

        Assert.Contains("<span class=\"outcome\">Not run</span>", glyph);
        Assert.DoesNotContain("<rect", glyph);
    }
}
