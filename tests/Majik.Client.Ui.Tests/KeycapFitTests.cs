using Majik.Client.Ui.Interaction;

namespace Majik.Client.Ui.Tests;

/// <summary>A button's label never runs into its keycap (#23, #147): the keycap sits <c>inset</c>
/// from the LEFT edge. The label stays centred on the button when that clears the keycap by the
/// gap; otherwise it is centred in the space right of the keycap (shifted); otherwise it shrinks to
/// a floor, and at the floor the keycap is dropped.</summary>
public class KeycapFitTests
{
    // 400 wide button, keycap 60 wide 34 from the left: its right edge is at 94, the label may
    // start at 102 and end at 366 (the same inset on the right). Centred, that is a label of 196.
    private static KeycapFit.Result Fit(float label, int size = 26, int floor = 20) =>
        KeycapFit.Choose(buttonWidth: 400, labelWidth: label, keycapWidth: 60, inset: 34, gap: 8, fontSize: size, minFontSize: floor);

    [Fact]
    public void ShortLabel_StaysCentred_AtFullSize_WithTheKeycap() =>
        Fit(120).Should().Be(new KeycapFit.Result(26, true, 0));

    [Fact]
    public void LabelThatJustClearsCentred_IsNotShifted() =>
        Fit(196).Should().Be(new KeycapFit.Result(26, true, 0));

    [Fact]
    public void LabelTooWideToCentre_ButFittingRightOfTheKeycap_IsCentredInThatSpace()
    {
        // The space is 102..366: its centre is 234, the button's 200: shift 34 (label 220 -> 124..344).
        Fit(220).Should().Be(new KeycapFit.Result(26, true, 34));
        Fit(264).Should().Be(new KeycapFit.Result(26, true, 34));
    }

    [Fact]
    public void LongLabel_ShrinksUntilItFitsRightOfTheKeycap()
    {
        // 300 * s / 26 <= 264 -> s = 22 (253.8); at 23 it is 265.4.
        Fit(300).Should().Be(new KeycapFit.Result(22, true, 34));
    }

    [Fact]
    public void LabelTooLongEvenAtTheFloor_DropsTheKeycap_AtFullSize_Centred() =>
        Fit(400).Should().Be(new KeycapFit.Result(26, false, 0));

    [Fact]
    public void NoRoomAtAll_ForTheKeycap_DropsIt() =>
        KeycapFit.Choose(80, 20, 60, 34, 8, 13, 12).ShowKeycap.Should().BeFalse();

    [Fact]
    public void TheLabelNeverTouchesTheKeycap_AtAnyWidth()
    {
        for (var w = 120; w <= 600; w += 7)
        {
            var r = KeycapFit.Choose(w, 230, 60, 34, 8, 26, 20);
            if (!r.ShowKeycap) { r.LabelShift.Should().Be(0); continue; }
            var label = 230f * r.FontSize / 26;
            var left = (w - label) / 2 + r.LabelShift;
            left.Should().BeGreaterThanOrEqualTo(34 + 60 + 8 - 0.001f);
            (left + label).Should().BeLessThanOrEqualTo(w - 34 + 0.001f);
        }
    }
}
