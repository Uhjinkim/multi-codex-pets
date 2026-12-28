using System.Globalization;

namespace MultiCodexPets.Core;

public enum LabelPosition { Hidden, Above, Below }
public enum CursorTracking { Off, Always, WhenShaken }

public sealed record PetNameLabel
{
    public LabelPosition Position { get; init; }
    public double FontSize { get; init; } = 12;
    public string ColorHex { get; init; } = "FFFFFF";
    public string BackgroundHex { get; init; } = "000000";
    public double BackgroundOpacity { get; init; } = 0.65;

    public static uint Rgb(string? hex, uint fallback) =>
        hex?.Length == 6 && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var value)
            ? value : fallback;

    public PetRect Frame(PetRect pet, double width, double height, PetRect screen, double gap = 3)
    {
        var above = new PetRect(pet.Center.X - width / 2, pet.Y - height - gap, width, height);
        var below = above with { Y = pet.Bottom + gap };
        var (preferred, alternate) = Position == LabelPosition.Above ? (above, below) : (below, above);
        return (preferred.Y >= screen.Y && preferred.Bottom <= screen.Bottom ? preferred : alternate).FittedTo(screen);
    }
}

public sealed record SavedDirectionLayout(string SheetHash, IReadOnlyList<DirectionCell> Cells);

public sealed record PetPreferences
{
    public PetRect? Frame { get; init; }
    public string? ScreenId { get; init; }
    public bool PositionLocked { get; init; }
    public bool Muted { get; init; }
    public string? CustomName { get; init; }
    public PetNameLabel NameLabel { get; init; } = new();
    public CursorTracking? CursorTracking { get; init; }
    public double SoundVolume { get; init; } = 1;
    public double? Scale { get; init; }
    public SavedDirectionLayout? DirectionLayout { get; init; }

    public double ResolvedScale(double shared) => Math.Clamp(Scale ?? shared, 0.5, 2);

    public static string? CleanName(string value)
    {
        var name = string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 ? null : name;
    }
}

public static class CatalogSearch
{
    public static string SoundUrl(string query) =>
        "https://www.myinstants.com/ko/search/?name=" + Uri.EscapeDataString(query.Trim());

    public static string PetUrl(string query) =>
        "https://codex-pets.net/#/?q=" + Uri.EscapeDataString(query.Trim());
}
