using System.Text.Json;

namespace MultiCodexPets.Core;

public enum PetSoundRole { Click, Notification }

/// <summary>Uses the same folder layout and role file as the macOS app.</summary>
public sealed class PetSoundLibrary(string codexHome)
{
    private sealed class Roles
    {
        public List<string> ExcludedFromClick { get; set; } = [];
        public List<string> Notifications { get; set; } = [];
        public Dictionary<string, List<string>> NotificationsByActivity { get; set; } = [];

        /// <summary>The pool for a state; a missing override starts from the default pool.</summary>
        public List<string> Pool(string? key)
        {
            if (key is null) return Notifications;
            if (!NotificationsByActivity.TryGetValue(key, out var names))
                NotificationsByActivity[key] = names = [.. Notifications];
            return names;
        }
    }

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public static readonly string[] Extensions = [".wav", ".mp3", ".m4a", ".aif", ".aiff", ".caf"];

    public string? Folder(string petId) =>
        petId is "" or "." or ".." || petId.AsSpan().IndexOfAny("/\\:\0") >= 0 ? null
            : Path.Combine(codexHome, "pet-sounds", petId);

    public List<string> Sounds(string petId, PetSoundRole? role = null, string? key = null)
    {
        if (Folder(petId) is not { } folder) return [];
        List<string> sounds;
        try
        {
            sounds = [.. new DirectoryInfo(folder).EnumerateFiles()
                .Where(file => !file.Name.StartsWith('.') && !file.Attributes.HasFlag(FileAttributes.Hidden) && IsSupported(file.Name))
                .Select(file => file.FullName).OrderBy(Path.GetFileName, StringComparer.Ordinal)];
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
        Roles roles = new();
        try
        {
            var marker = Path.Combine(folder, ".selected-sound");
            var selected = File.Exists(marker) ? File.ReadAllText(marker) : null;
            sounds = [.. sounds.OrderBy(sound => Path.GetFileName(sound) != selected)];
            roles = Load(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { }
        return role switch
        {
            null => sounds,
            PetSoundRole.Click => [.. sounds.Where(sound => !roles.ExcludedFromClick.Contains(Path.GetFileName(sound)))],
            _ => [.. sounds.Where(sound => roles.Pool(key).Contains(Path.GetFileName(sound)))],
        };
    }

    public void SetUsage(bool enabled, string filename, string petId, PetSoundRole role, string? key = null)
    {
        if (Folder(petId) is not { } folder || !Sounds(petId).Any(sound => Path.GetFileName(sound) == filename))
            throw new FileNotFoundException(null, filename);
        var roles = Load(folder);
        // Click use is opt-out and alert use is opt-in.
        var names = role == PetSoundRole.Click ? roles.ExcludedFromClick : roles.Pool(key);
        names.Remove(filename);
        if (enabled == (role == PetSoundRole.Notification)) names.Add(filename);
        Save(roles, folder);
    }

    public void UseDefaultPool(string petId, string key)
    {
        if (Folder(petId) is not { } folder || !Directory.Exists(folder)) return;
        var roles = Load(folder);
        if (roles.NotificationsByActivity.Remove(key)) Save(roles, folder);
    }

    public string Import(string source, string petId, PetSoundRole role = PetSoundRole.Click, string? key = null)
    {
        if (Folder(petId) is not { } folder) throw new ArgumentException("Invalid pet ID.", nameof(petId));
        if (!IsSupported(source) || !File.Exists(source)) throw new InvalidDataException(Path.GetFileName(source));
        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(source);
        var alreadyInFolder = !name.StartsWith('.') && string.Equals(
            Path.GetDirectoryName(Path.GetFullPath(source)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase);
        if (name.StartsWith('.')) name = "sound-" + name[1..];
        var destination = Path.Combine(folder, name);
        if (!alreadyInFolder)
        {
            while (File.Exists(destination))
                destination = Path.Combine(folder,
                    $"{Path.GetFileNameWithoutExtension(name)}-{Guid.NewGuid().ToString("N")[..8]}{Path.GetExtension(name)}");
            File.Copy(source, destination);
        }
        try
        {
            name = Path.GetFileName(destination);
            // A hidden source would otherwise stay hidden from the library.
            File.SetAttributes(destination, File.GetAttributes(destination) & ~FileAttributes.Hidden);
            var roles = Load(folder);
            roles.ExcludedFromClick.Remove(name);
            if (role == PetSoundRole.Notification)
            {
                roles.ExcludedFromClick.Add(name);
                var names = roles.Pool(key);
                names.Remove(name);
                names.Add(name);
            }
            Save(roles, folder);
            AtomicFile.Write(Path.Combine(folder, ".selected-sound"), name);
        }
        catch
        {
            if (!alreadyInFolder) File.Delete(destination);
            throw;
        }
        return destination;
    }

    private static bool IsSupported(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    private static Roles Load(string folder)
    {
        var path = Path.Combine(folder, ".sound-roles.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<Roles>(File.ReadAllText(path), Json) ?? new() : new();
    }

    private static void Save(Roles roles, string folder) =>
        AtomicFile.Write(Path.Combine(folder, ".sound-roles.json"), JsonSerializer.Serialize(roles, Json));
}

public static class AtomicFile
{
    public static void Write(string path, string text)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, text);
        File.Move(temporary, path, overwrite: true);
    }
}
