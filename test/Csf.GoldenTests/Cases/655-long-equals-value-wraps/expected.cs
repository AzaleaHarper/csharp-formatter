// An enum member's value and a parameter's default value stay on their line while it fits;
// one too long for its line goes after `=` on the next line, laid out as an initialized
// declaration's value is (flat-island parity, 2026-12-13).
namespace Goldens.Equals;

[System.Flags]
public enum WateringTechniqueKind
{
    None = 0,
    Sprinkle = 1,
    DripEmitters = 2,
    SubsurfaceSoaking = 4,
    FloodFurrows = 8,
    SprinkleAndDripEmitters
        = Sprinkle | DripEmitters,
    SprinkleDripEmittersSubsurfaceSoakingAndFloodFurrows
        = Sprinkle
            | DripEmitters
            | SubsurfaceSoaking
            | FloodFurrows,
}

public class Policy
{
    public void Allow(
        WateringTechniqueKind methods = WateringTechniqueKind.Sprinkle) { }

    public void Require(
        WateringTechniqueKind wateringMethods
            = WateringTechniqueKind.Sprinkle
                | WateringTechniqueKind.DripEmitters) { }
}
