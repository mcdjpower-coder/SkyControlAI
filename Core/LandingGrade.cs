namespace SkyControl;

/// <summary>Bewertung der Landerate (ft/min beim Aufsetzen) in einfachen Stufen.</summary>
public static class LandingGrade
{
    public static string Describe(int? rateFpm) => rateFpm is not { } rate ? "unbekannt" : Math.Abs(rate) switch
    {
        <= 120 => "butterweich",
        <= 240 => "sanft",
        <= 360 => "fest",
        <= 600 => "hart",
        _ => "sehr hart"
    };
}
