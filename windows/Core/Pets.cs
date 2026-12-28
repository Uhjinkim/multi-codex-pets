using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace MultiCodexPets.Core;

public static class PetAtlas
{
    public const int Columns = 8, CellWidth = 192, CellHeight = 208, Width = Columns * CellWidth;

    /// <returns>1, 2, or null when the size is not a supported pet sheet.</returns>
    public static int? Version((int Width, int Height)? size) => size switch
    {
        (Width, 9 * CellHeight) => 1,
        (Width, 11 * CellHeight) => 2,
        _ => null,
    };

    /// <summary>Direction zero is 12 o'clock; directions advance clockwise.</summary>
    public static AnimationFrame? LookFrame(PetPoint pointer, PetPoint center, double deadzone)
    {
        var dx = pointer.X - center.X;
        var dy = center.Y - pointer.Y;
        if (!double.IsFinite(dx) || !double.IsFinite(dy) || pointer.DistanceTo(center) <= Math.Max(0, deadzone)) return null;
        var direction = ((int)Math.Round(Math.Atan2(dx, dy) / (Math.PI / 8), MidpointRounding.AwayFromZero) + 16) % 16;
        return new(9 + direction / Columns, direction % Columns);
    }

    /// <summary>Reads PNG or WebP dimensions from the header without decoding.</summary>
    public static (int Width, int Height)? ReadSize(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 24 && data[..8].SequenceEqual(PngSignature)
            && data[12..16].SequenceEqual("IHDR"u8))
            return (BinaryPrimitives.ReadInt32BigEndian(data[16..]), BinaryPrimitives.ReadInt32BigEndian(data[20..]));
        if (data.Length < 20 || !data[..4].SequenceEqual("RIFF"u8) || !data[8..12].SequenceEqual("WEBP"u8)) return null;
        long offset = 12;
        while (offset + 8 <= data.Length)
        {
            var type = data.Slice((int)offset, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(data[((int)offset + 4)..]);
            var start = offset + 8;
            if (start + size > data.Length) return null;
            var chunk = data.Slice((int)start, (int)size);
            if (type.SequenceEqual("VP8X"u8))
                return size < 10 ? null : (Int24(chunk[4..]) + 1, Int24(chunk[7..]) + 1);
            if (type.SequenceEqual("VP8L"u8))
            {
                if (size < 5 || chunk[0] != 47) return null;
                var packed = BinaryPrimitives.ReadUInt32LittleEndian(chunk[1..]);
                return ((int)(packed & 16_383) + 1, (int)((packed >> 14) & 16_383) + 1);
            }
            if (type.SequenceEqual("VP8 "u8))
                return size < 10 || chunk[3] != 157 || chunk[4] != 1 || chunk[5] != 42 ? null
                    : (BinaryPrimitives.ReadUInt16LittleEndian(chunk[6..]) & 16_383,
                        BinaryPrimitives.ReadUInt16LittleEndian(chunk[8..]) & 16_383);
            offset = start + size + size % 2;
        }
        return null;
    }

    private static ReadOnlySpan<byte> PngSignature => [137, 80, 78, 71, 13, 10, 26, 10];
    private static int Int24(ReadOnlySpan<byte> data) => data[0] | data[1] << 8 | data[2] << 16;
}

public sealed record DirectionCell(int Source, bool Mirrored = false);

/// <summary>Two running rows followed by the two V2 gaze rows.</summary>
public sealed class PetDirectionLayout : IEquatable<PetDirectionLayout>
{
    private static readonly int[] Rows = [1, 2, 9, 10];
    private readonly DirectionCell[] cells;
    public IReadOnlyList<DirectionCell> Cells => cells;

    public PetDirectionLayout() => cells = [.. Enumerable.Range(0, 32).Select(index => new DirectionCell(index))];
    private PetDirectionLayout(DirectionCell[] cells) => this.cells = cells;

    public static PetDirectionLayout? From(IReadOnlyList<DirectionCell>? cells) =>
        cells is { Count: 32 } && cells.Select(cell => cell.Source).Order().SequenceEqual(Enumerable.Range(0, 32))
        && cells.Index().All(item => item.Index < 16 == item.Item.Source < 16) ? new([.. cells]) : null;

    public PetDirectionLayout Copy() => new([.. cells]);

    public void Swap(int first, int second)
    {
        if (first is >= 0 and < 32 && second is >= 0 and < 32 && first < 16 == second < 16)
            (cells[first], cells[second]) = (cells[second], cells[first]);
    }

    public void SwapRunningRows()
    {
        for (var index = 0; index < 8; index++) Swap(index, index + 8);
    }

    public void Mirror(int index) => cells[index] = cells[index] with { Mirrored = !cells[index].Mirrored };

    public static AnimationFrame Frame(int index) => new(Rows[index / 8], index % 8);

    public (AnimationFrame Frame, bool Mirrored) Resolve(AnimationFrame frame)
    {
        var row = Array.IndexOf(Rows, frame.Row);
        if (row < 0 || frame.Column is < 0 or >= 8) return (frame, false);
        var cell = cells[row * 8 + frame.Column];
        return (Frame(cell.Source), cell.Mirrored);
    }

    public bool Equals(PetDirectionLayout? other) => other is not null && cells.SequenceEqual(other.cells);
    public override bool Equals(object? other) => Equals(other as PetDirectionLayout);
    public override int GetHashCode() => cells.Aggregate(0, HashCode.Combine);
}

/// <param name="SheetData">Set for built-in pets, whose sheet lives inside the Codex app archive.</param>
public sealed record PetPackage(
    string Id, string DisplayName, string SheetPath, int Version, bool IsCustom = true, byte[]? SheetData = null)
{
    public PetDirectionLayout? DirectionLayout { get; init; }

    public string? SheetHash()
    {
        try { return Convert.ToHexStringLower(SHA256.HashData(SheetData ?? File.ReadAllBytes(SheetPath))); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }
}

public sealed class PetPackageLoader(string? codexHome = null)
{
    private sealed record Manifest(string? Id, string? DisplayName, int? SpriteVersionNumber, string? SpritesheetPath);
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public string CodexHome { get; } = codexHome ?? DefaultCodexHome();
    public string PetsDirectory => Path.Combine(CodexHome, "pets");

    public static string DefaultCodexHome() =>
        Environment.GetEnvironmentVariable("CODEX_HOME") is { } home && !string.IsNullOrWhiteSpace(home) ? home.Trim()
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

    public List<PetPackage> Load(IReadOnlySet<string>? excluding = null)
    {
        try
        {
            Directory.CreateDirectory(PetsDirectory);
            return [.. new DirectoryInfo(PetsDirectory).EnumerateDirectories()
                .Where(folder => !folder.Name.StartsWith('.') && !folder.Attributes.HasFlag(FileAttributes.Hidden)
                    && excluding?.Contains(folder.Name) != true)
                .Select(LoadPackage).OfType<PetPackage>()
                .OrderBy(pet => pet.DisplayName, StringComparer.CurrentCultureIgnoreCase)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    private static PetPackage? LoadPackage(DirectoryInfo folder)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<Manifest>(
                File.ReadAllText(Path.Combine(folder.FullName, "pet.json")), Json);
            if (manifest is null || SheetPath(Clean(manifest.SpritesheetPath) ?? "spritesheet.webp", folder.FullName) is not { } sheet
                || PetAtlas.Version(PetAtlas.ReadSize(File.ReadAllBytes(sheet))) is not { } version
                || (manifest.SpriteVersionNumber ?? version) != version) return null;
            return new(folder.Name, Clean(manifest.DisplayName) ?? Clean(manifest.Id) ?? folder.Name, sheet, version);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {
            return null;
        }
    }

    private static string? SheetPath(string path, string folder)
    {
        // Rejects absolute and drive-relative paths as well as "..", so a package cannot read outside its folder.
        if (Path.IsPathRooted(path) || path.Contains(':') || path.Contains('\0')) return null;
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        var resolved = Path.GetFullPath(Path.Combine(root, path));
        return resolved.StartsWith(root, StringComparison.Ordinal) ? resolved : null;
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Reads the pets bundled in the locally installed Codex app without extracting them.</summary>
public static class CodexDefaultPetLoader
{
    private static readonly string[] Ids = ["codex", "dewey", "fireball", "rocky", "seedy", "stacky", "bsod", "null-signal"];
    private static readonly string[] Names = ["Codex", "Dewey", "Fireball", "Rocky", "Seedy", "Stacky", "BSOD", "Null Signal"];

    public static List<PetPackage> Load(string? codexApp)
    {
        if (codexApp is null) return [];
        var archive = new[] { Path.Combine(codexApp, "resources", "app.asar"), Path.Combine(codexApp, "app", "resources", "app.asar") }
            .FirstOrDefault(File.Exists);
        if (archive is null) return [];
        try
        {
            using var file = new FileStream(archive, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var prefix = new byte[16];
            file.ReadExactly(prefix);
            var headerSize = BinaryPrimitives.ReadUInt32LittleEndian(prefix.AsSpan(12));
            // The second pickle field is the header block size, so file data starts right after it.
            var dataStart = 8L + BinaryPrimitives.ReadUInt32LittleEndian(prefix.AsSpan(4));
            if (headerSize == 0 || headerSize > file.Length - 16) return [];
            var header = new byte[headerSize];
            file.ReadExactly(header);
            using var document = JsonDocument.Parse(header);
            if (document.RootElement.Field("files")?.Field("webview")?.Field("files")?.Field("assets")?.Field("files")
                is not { ValueKind: JsonValueKind.Object } assets) return [];
            List<(int Order, PetPackage Pet)> pets = [];
            foreach (var asset in assets.EnumerateObject())
            {
                var marker = asset.Name.IndexOf("-spritesheet-v4-", StringComparison.Ordinal);
                var order = marker < 0 || !asset.Name.EndsWith(".webp") ? -1 : Array.IndexOf(Ids, asset.Name[..marker]);
                if (order < 0 || asset.Value.Field("size") is not { ValueKind: JsonValueKind.Number } sizeField
                    || !sizeField.TryGetInt32(out var size) || !long.TryParse(asset.Value.Text("offset"), out var offset)
                    || size < 0 || offset < 0 || offset > file.Length - dataStart - size) continue;
                var data = new byte[size];
                file.Position = dataStart + offset;
                file.ReadExactly(data);
                if (PetAtlas.Version(PetAtlas.ReadSize(data)) is { } version)
                    pets.Add((order, new($"codex-default-{Ids[order]}", Names[order], archive, version, false, data)));
            }
            return [.. pets.OrderBy(item => item.Order).Select(item => item.Pet)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return []; }
    }
}
