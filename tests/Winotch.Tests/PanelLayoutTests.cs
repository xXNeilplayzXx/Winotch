using Winotch;

namespace Winotch.Tests;

/// <summary>PanelLayout.SplitColumns balances the expanded panel's two-column
/// mode (Horizontal open direction): visible cards in persisted order are
/// split so column heights stay even, order preserved, left column first.</summary>
public class PanelLayoutTests
{
    private static PanelLayout.PanelCard Card(string id, double height) => new(id, height);

    [Fact]
    public void EmptyList_ReturnsTwoEmptyColumns()
    {
        var result = PanelLayout.SplitColumns(Array.Empty<PanelLayout.PanelCard>());
        Assert.Equal(2, result.Count);
        Assert.All(result, c => Assert.Empty(c));
    }

    [Fact]
    public void SingleCard_GoesInLeftColumn()
    {
        var result = PanelLayout.SplitColumns(new[] { Card("clock", 88) });
        Assert.Single(result[0]);
        Assert.Equal("clock", result[0][0].Id);
        Assert.Empty(result[1]);
    }

    [Fact]
    public void ZeroHeightCards_AreExcluded()
    {
        var result = PanelLayout.SplitColumns(new[] { Card("clock", 88), Card("media", 0), Card("notes", 104) });
        Assert.Equal(new[] { "clock", "notes" }, result.SelectMany(c => c).Select(c => c.Id));
    }

    [Fact]
    public void BalancedSplit_EvenHeights_AlternateColumns()
    {
        var cards = new[] { Card("a", 100), Card("b", 100), Card("c", 100), Card("d", 100) };
        var result = PanelLayout.SplitColumns(cards);
        Assert.Equal(new[] { "a", "b" }, result[0].Select(c => c.Id));
        Assert.Equal(new[] { "c", "d" }, result[1].Select(c => c.Id));
    }

    [Fact]
    public void BalancedSplit_TallCardMovesToSecondColumn()
    {
        // Total 400, half 200: "a" (150) fits column 0; "b" (250) pushes the
        // accumulator past half, so b/c/d land in column 1.
        var cards = new[] { Card("a", 150), Card("b", 250), Card("c", 60), Card("d", 40) };
        var result = PanelLayout.SplitColumns(cards);
        Assert.Equal(new[] { "a" }, result[0].Select(c => c.Id));
        Assert.Equal(new[] { "b", "c", "d" }, result[1].Select(c => c.Id));
    }

    [Fact]
    public void Order_IsPreservedWithinColumns()
    {
        var cards = new[] { Card("z", 50), Card("m", 50), Card("a", 50), Card("q", 50) };
        var result = PanelLayout.SplitColumns(cards);
        Assert.Equal(new[] { "z", "m" }, result[0].Select(c => c.Id));
        Assert.Equal(new[] { "a", "q" }, result[1].Select(c => c.Id));
    }

    [Fact]
    public void SingleColumnRequest_ReturnsOneColumn()
    {
        var cards = new[] { Card("a", 100), Card("b", 100) };
        var result = PanelLayout.SplitColumns(cards, columns: 1);
        Assert.Single(result);
        Assert.Equal(new[] { "a", "b" }, result[0].Select(c => c.Id));
    }

    [Fact]
    public void RealisticWidgetMix_SplitsIntoBalancedColumns()
    {
        // clock 88, system 62, media 112, notes 104 → total 366, half 183.
        // clock+system = 150 ≤ 183 stays left; media+notes fill the right.
        var cards = new[] { Card("clock", 88), Card("system", 62), Card("media", 112), Card("notes", 104) };
        var result = PanelLayout.SplitColumns(cards);
        Assert.Equal(new[] { "clock", "system" }, result[0].Select(c => c.Id));
        Assert.Equal(new[] { "media", "notes" }, result[1].Select(c => c.Id));
        var left = result[0].Sum(c => c.Height);
        var right = result[1].Sum(c => c.Height);
        Assert.True(Math.Abs(left - right) <= 130, $"columns wildly unbalanced: {left} vs {right}");
    }

    [Theory]
    [InlineData(WidgetScale.Compact)]
    [InlineData(WidgetScale.Standard)]
    [InlineData(WidgetScale.Large)]
    public void FocusWidgetControls_StayInsideTheScaledCard(WidgetScale scale)
    {
        var factor = scale.Factor();
        var cardHeight = FocusWidgetLayout.CardHeight * factor;
        const double chipHalfHeight = 14;
        var rowYs = new[]
        {
            FocusWidgetLayout.ChipRowOneY,
            FocusWidgetLayout.ChipRowTwoY,
            FocusWidgetLayout.ChipRowThreeY,
            FocusWidgetLayout.DiscRowY + FocusWidgetLayout.DiscDiameter / 2,
            FocusWidgetLayout.ActionRowY,
            FocusWidgetLayout.QuietRowY,
            FocusWidgetLayout.StackedChipOneY,
            FocusWidgetLayout.StackedChipTwoY,
            FocusWidgetLayout.StackedQuietY,
        };

        Assert.All(rowYs, rowY => Assert.InRange((rowY + chipHalfHeight) * factor, 0, cardHeight));
        Assert.True((FocusWidgetLayout.ChipRowThreeY + chipHalfHeight + 8) * factor < cardHeight,
            "The bottom focus controls must leave visible padding before the card border.");
        // The running card's ring and the end time under it are one group: the
        // whole figure has to clear the card's border at every size.
        Assert.True((FocusWidgetLayout.RingTop + FocusWidgetLayout.RingDiameter) * factor < cardHeight,
            "The focus ring must fit inside the scaled card.");
        Assert.True((FocusWidgetLayout.EndsAtY + 12) * factor < cardHeight,
            "The end time under the ring must leave padding before the card border.");
    }

    [Theory]
    [InlineData(370, 1.0)]
    [InlineData(290, 1.0)]
    [InlineData(370, 1.15)]
    [InlineData(290, 1.15)]
    public void FocusRingColumn_LeavesARealColumnAtEveryCardWidthAndScale(double width, double scale)
    {
        // 370 is a full-width card and 290 the two-column one; 1.15 is the
        // Large widget scale, where the card body is laid out at width / scale
        // and the ring must still leave the 16px inset inside the scaled card.
        var card = width / scale;
        var column = FocusWidgetLayout.RingColumnWidth(card);
        Assert.True(column > 100, "The ring's column must leave room for the chips.");
        Assert.True(FocusWidgetLayout.RingLeft + FocusWidgetLayout.RingDiameter +
            FocusWidgetLayout.RingGutter + column + FocusWidgetLayout.RingLeft <= card + 0.001);
    }

    [Theory]
    [InlineData(238.0, 46.3, 79.5, true)]   // 370px card: the pair fits one row
    [InlineData(186.3, 46.3, 79.5, true)]   // 290px card, Standard: still one row
    [InlineData(120.2, 46.3, 79.5, false)]  // 290px card, Large: the pair stacks
    public void FocusRunningChips_FitOneRowOrStack(double columnWidth, double first,
        double second, bool oneRow) =>
        Assert.Equal(oneRow, FocusWidgetLayout.ChipsFitOneRow(columnWidth, first, second));

    [Fact]
    public void FocusRunningChips_FitTheNarrowestTwoColumnCard()
    {
        // The narrowest card the panel lays out in two columns holds the widest
        // running chip (auto-break measures 79.5 at the 11px label size), so
        // the release never depends on a wider window.
        var column = FocusWidgetLayout.RingColumnWidth(FocusWidgetLayout.MinimumCardWidth);
        Assert.True(column > 0);
        Assert.True(FocusWidgetLayout.ChipsFitOneRow(column, 79.5, 0),
            "The narrowest two-column card must hold the widest chip.");
    }

    [Fact]
    public void FocusStackedChips_StayClearOfTheDiscsAndTheCardsPad()
    {
        // The stack's first row clears the transport discs above it and its
        // last row keeps clear of the card's bottom padding: assert the top
        // edge (not the bottom) and the bottom padding separately.
        var discBottom = FocusWidgetLayout.DiscRowY + FocusWidgetLayout.DiscDiameter / 2;
        Assert.All(
            new[]
            {
                FocusWidgetLayout.StackedChipOneY, FocusWidgetLayout.StackedChipTwoY,
                FocusWidgetLayout.StackedQuietY,
            },
            cy =>
            {
                Assert.True(cy - 14 >= discBottom + 4, "The stack must clear the discs.");
                Assert.True(cy + 14 <= FocusWidgetLayout.CardHeight - 8,
                    "The stack must clear the card's bottom padding.");
            });
    }

    [Fact]
    public void FocusWidgetChipRows_CenterWithinNarrowCards()
    {
        var rows = new[]
        {
            new[] { 60d, 60d },
            new[] { 68d, 68d },
            new[] { 68d, 102d },
            new[] { 54d, 46d, 49d, 81d },
        };

        foreach (var row in rows)
        {
            var centers = FocusWidgetLayout.CenteredChipCenters(290, row, gap: 6);
            Assert.Equal(row.Length, centers.Length);
            for (var i = 0; i < row.Length; i++)
            {
                Assert.InRange(centers[i] - row[i] / 2, 10, 280);
                Assert.InRange(centers[i] + row[i] / 2, 10, 280);
            }
        }
    }

    [Theory]
    [InlineData(0, 4, 1)]
    [InlineData(4, 4, 1)]
    [InlineData(12, 4, 3)]
    [InlineData(12, 3, 4)]
    [InlineData(13, 4, 4)]
    [InlineData(13, 3, 5)]
    [InlineData(40, 4, 4)]
    [InlineData(40, 3, 5)]
    public void LauncherRows_IncludeTheOverflowTile(int apps, int columns, int expected)
    {
        // Twelve apps fill the grid; a thirteenth is the "+N more" tile, which
        // needs a row of its own. The card height and the paint both read this,
        // so a thirteenth app can no longer be clipped away.
        Assert.Equal(expected, PanelLayout.LauncherRows(apps, columns));
    }

    [Fact]
    public void LauncherRows_NeverDivideByZero()
    {
        // A caller that forgot the column count falls back to one column, so
        // twelve apps are twelve rows rather than a crash.
        Assert.Equal(12, PanelLayout.LauncherRows(12, 0));
        Assert.Equal(1, PanelLayout.LauncherRows(0, 0));
    }

    [Fact]
    public void ClipboardEmptyCardHeight_IsUnscaledAndMatchesTheDrawConstants()
    {
        // The empty clipboard card draws its hint at top+44 with 15px line
        // steps and a 12px bottom pad. The size factor is applied once, by
        // WidgetCardHeight — this used to multiply it here too, so the empty
        // card scaled by f² and looked cramped at Compact and huge at Large.
        Assert.Equal(44 + 0 * 15 + 12, PanelLayout.ClipboardEmptyCardHeight(0));
        Assert.Equal(44 + 1 * 15 + 12, PanelLayout.ClipboardEmptyCardHeight(1));
        Assert.Equal(44 + 3 * 15 + 12, PanelLayout.ClipboardEmptyCardHeight(3));

        var unscaled = PanelLayout.ClipboardEmptyCardHeight(3);
        Assert.Equal(unscaled * 0.85, unscaled * WidgetScale.Compact.Factor(), 6);
        Assert.Equal(unscaled * 1.15, unscaled * WidgetScale.Large.Factor(), 6);
        // A squared factor would land here instead — the regression guard.
        Assert.NotEqual(unscaled * 0.85 * 0.85, unscaled * WidgetScale.Compact.Factor(), 6);
    }
}
