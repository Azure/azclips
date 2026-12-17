// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using Azclips.Perf.Tool.Model;
using Azclips.Perf.Tool.Report;
using static Azclips.Perf.Tool.Tests.TestRuns;

namespace Azclips.Perf.Tool.Tests;

public class RangeChartTests
{
    [Fact]
    public void Render_OrdersSlowestFirstThenCasesWithoutStatisticsWithoutBars()
    {
        var svg = RangeChart.Render(
        [
            Case("Get", 2e6),
            Case("Delete", null, CaseOutcome.Failed),
            Case("List", 9e6),
            Case("Create", null, CaseOutcome.NotRun),
        ]);

        var order = new[] { "CLI: List", "CLI: Get", "CLI: Delete", "CLI: Create" }
            .Select(name => svg.IndexOf($">{name}</text>", StringComparison.Ordinal))
            .ToArray();
        Assert.All(order, index => Assert.True(index >= 0));
        Assert.Equal(order.Order(), order);
        Assert.Equal(2, svg.Split("<rect ").Length - 1);
        Assert.Contains(">Failed</text>", svg);
        Assert.Contains(">Not run</text>", svg);
    }

    [Fact]
    public void Render_DrawsBarsFromZeroOnARoundedAxis()
    {
        // Mean 10 ms, max 11 ms: the axis runs 0–12.5 ms in 2.5 ms steps.
        var svg = RangeChart.Render([Case("List", 10_000_000)]);

        Assert.Contains($"width=\"{RangeChart.PlotWidth * 10 / 12.5:0.#}\" height=\"14\"", svg);
        Assert.Contains(">0</text>", svg);
        Assert.Contains(">2.5 ms</text>", svg);
        Assert.Contains(">12.5 ms</text>", svg);
        Assert.DoesNotContain(">15 ms</text>", svg);
        Assert.Contains("<title>CLI: List: mean 10.00 ms ± 500.0 µs, median 10.00 ms, min 9.00 ms, max 11.00 ms</title>", svg);
    }

    [Fact]
    public void Render_WithoutStatistics_IsEmpty()
    {
        Assert.Equal("", RangeChart.Render([Case("List", null, CaseOutcome.Failed)]));
    }
}
