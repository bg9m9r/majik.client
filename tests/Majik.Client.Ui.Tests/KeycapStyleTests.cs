using Majik.Client.Ui.Audit;
using Majik.Client.Ui.Interaction;

namespace Majik.Client.Ui.Tests;

/// <summary>The keycap on a button is full-strength and clearly filled (#147), and legible on every
/// button colour: dark ink on a lit face is a solid dark chip with the face's light colour on it;
/// light ink on glass is a darker inset with the ink as its border and letters.</summary>
public class KeycapStyleTests
{
    private static readonly Rgba TextSoft = Rgba.FromHex(0xcfd8e3), Text = Rgba.FromHex(0xeef3f9), Muted = Rgba.FromHex(0x9fb0c4);
    private static readonly Rgba GlassTop = Rgba.FromHex(0x1b2838), GlassBottom = Rgba.FromHex(0x0a111b);

    // (name, ink, the face's light top colour, the face's colours the keycap can sit on)
    public static IEnumerable<object[]> Lit() =>
    [
        ["gold", Rgba.FromHex(0x1e1204), Rgba.FromHex(0xffe09a), new[] { 0xffe09a, 0xf0a13c, 0xc9731c }],
        ["ember", Rgba.FromHex(0x240a02), Rgba.FromHex(0xffc49a), new[] { 0xffc49a, 0xf0703c, 0xb9431c }],
        ["green", Rgba.FromHex(0x04200f), Rgba.FromHex(0xc6f3d4), new[] { 0xc6f3d4, 0x5fbf85, 0x2f8a55 }],
    ];

    [Theory, MemberData(nameof(Lit))]
    public void OnALitButton_TheKeycapIsASolidChip_WithFullInkBorder_AndLegibleLetters(string name, Rgba ink, Rgba top, int[] faces)
    {
        var s = KeycapStyle.For(ink, top, disabled: false);
        s.Fill.A.Should().BeGreaterThanOrEqualTo(0.9f, name);
        s.Border.A.Should().Be(1f);
        s.Text.A.Should().Be(1f);
        var chip = s.Fill.Over(Rgba.FromHex(faces[1]));
        Contrast.Ratio(s.Text, chip).Should().BeGreaterThanOrEqualTo(Contrast.Body, name);
        // The chip itself stands out from the face under it.
        foreach (var f in faces) Contrast.Ratio(chip, Rgba.FromHex(f)).Should().BeGreaterThanOrEqualTo(3.0, name);
    }

    [Theory]
    [InlineData(0xcfd8e3)]
    [InlineData(0xeef3f9)]
    public void OnGlass_TheKeycapIsADarkerInset_WithTheInkAtFullStrength(int inkHex)
    {
        var ink = Rgba.FromHex(inkHex);
        var s = KeycapStyle.For(ink, null, disabled: false);
        s.Text.Should().Be(ink);
        s.Border.Should().Be(ink);
        s.Fill.A.Should().BeInRange(0.25f, 0.35f);
        Contrast.Luminance(s.Fill).Should().BeLessThan(0.01);
        foreach (var face in new[] { GlassTop, GlassBottom })
            Contrast.Ratio(s.Text, s.Fill.Over(face)).Should().BeGreaterThanOrEqualTo(Contrast.Body);
    }

    [Fact]
    public void ADisabledButton_KeepsTheDisabledInk_AtFullStrength_EvenOnALitFace()
    {
        var s = KeycapStyle.For(Muted, Rgba.FromHex(0xffe09a), disabled: true);
        s.Text.Should().Be(Muted);
        s.Border.Should().Be(Muted);
        s.Fill.A.Should().BeLessThan(0.5f);
    }
}
