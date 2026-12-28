namespace MultiCodexPets.Core;

/// <summary>Physical screen pixels; Y grows downward as in Win32.</summary>
public readonly record struct PetPoint(double X, double Y)
{
    public double DistanceTo(PetPoint other) => Math.Sqrt(Math.Pow(X - other.X, 2) + Math.Pow(Y - other.Y, 2));
}

public readonly record struct PetRect(double X, double Y, double Width, double Height)
{
    [System.Text.Json.Serialization.JsonIgnore] public double Right => X + Width;
    [System.Text.Json.Serialization.JsonIgnore] public double Bottom => Y + Height;
    [System.Text.Json.Serialization.JsonIgnore] public PetPoint Origin => new(X, Y);
    [System.Text.Json.Serialization.JsonIgnore] public PetPoint Center => new(X + Width / 2, Y + Height / 2);

    public bool Contains(PetPoint point) => point.X >= X && point.X < Right && point.Y >= Y && point.Y < Bottom;
    public bool Intersects(PetRect other) => X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    public PetRect FittedTo(PetRect screen) => this with
    {
        X = Math.Max(screen.X, Math.Min(X, screen.Right - Width)),
        Y = Math.Max(screen.Y, Math.Min(Y, screen.Bottom - Height)),
    };
}

/// <summary>Sizes are device-independent units.</summary>
public readonly record struct SettingsWindowLayout(
    double Width, double Height, double MinWidth, double MinHeight, double Scale)
{
    public static SettingsWindowLayout For(double visibleWidth, double visibleHeight)
    {
        var width = Math.Min(Math.Max(320, visibleWidth - 48), Math.Clamp(visibleWidth * 0.48, 720, 820));
        var height = Math.Min(Math.Max(240, visibleHeight - 80), Math.Clamp(visibleHeight * 0.78, 600, 920));
        return new(width, height, Math.Min(680, width), Math.Min(560, height),
            Math.Clamp(visibleHeight / 900, 1, 1.15));
    }
}
