using Majik.Client.Ui.Audit;

namespace Majik.Client.Ui.Interaction;

/// <summary>How a button's keycap is painted (#147): never dimmed. On a lit face (dark ink: gold,
/// ember, green) it is a solid dark chip, the ink, with the face's light colour for its letters and
/// edge; on glass (light ink) a darker inset (black at 30%) with the ink as its edge and letters. A
/// disabled button's keycap follows the disabled ink the same way the label does.</summary>
public static class KeycapStyle
{
    public sealed record Look(Rgba Fill, Rgba Border, Rgba Text);

    /// <summary>Luminance under which an ink is "dark" (the dark-on-light lit buttons).</summary>
    public const double DarkInk = 0.18;

    /// <param name="ink">The button's current label colour (the disabled one when disabled).</param>
    /// <param name="faceTop">The light colour at the top of a lit face; null on glass.</param>
    public static Look For(Rgba ink, Rgba? faceTop, bool disabled)
    {
        ink = ink with { A = 1 };
        if (!disabled && faceTop is { } top && Contrast.Luminance(ink) < DarkInk)
            return new Look(ink with { A = 0.95f }, top with { A = 1 }, top with { A = 1 });
        return new Look(new Rgba(0, 0, 0, 0.30f), ink, ink);
    }
}
