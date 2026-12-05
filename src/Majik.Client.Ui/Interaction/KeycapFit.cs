namespace Majik.Client.Ui.Interaction;

/// <summary>Fits a button's label beside the keycap at its left edge (#23, #147). The label stays
/// centred on the button when it clears the keycap by <c>gap</c>; otherwise it is centred in the
/// space between the keycap and the right inset (<see cref="Result.LabelShift"/>); otherwise it
/// shrinks, one point at a time, down to a floor; when even the floor does not fit, the keycap is
/// dropped and the label keeps its full size, centred (the key is still in the controls help).</summary>
public static class KeycapFit
{
    /// <param name="LabelShift">How far right of the button's centre the label's centre sits.</param>
    public sealed record Result(int FontSize, bool ShowKeycap, float LabelShift = 0);

    /// <param name="labelWidth">The label's width at <paramref name="fontSize"/> (text width scales with the size).</param>
    /// <param name="inset">The keycap's distance from the left edge.</param>
    /// <param name="rightPad">The label's least distance from the right edge (default: <paramref name="inset"/>).</param>
    public static Result Choose(float buttonWidth, float labelWidth, float keycapWidth, float inset, float gap, int fontSize, int minFontSize, float? rightPad = null)
    {
        var spaceLeft = inset + keycapWidth + gap;
        var spaceRight = buttonWidth - (rightPad ?? inset);
        for (var size = fontSize; size >= Math.Min(minFontSize, fontSize); size--)
        {
            var w = labelWidth * size / fontSize;
            if ((buttonWidth - w) / 2 >= spaceLeft && (buttonWidth + w) / 2 <= spaceRight) return new Result(size, true);
            if (w <= spaceRight - spaceLeft) return new Result(size, true, (spaceLeft + spaceRight) / 2 - buttonWidth / 2);
        }
        return new Result(fontSize, false);
    }
}
