using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MultiCodexPets.Core;

namespace MultiCodexPets;

internal enum BehaviorMode { Sessions, Walking, Manual }

internal sealed class AppSettings
{
    internal static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MultiCodexPets", "settings.json");

    /// <summary>Null until pets are first found.</summary>
    public List<string>? SelectedPetIds { get; set; }
    public BehaviorMode Mode { get; set; } = BehaviorMode.Sessions;
    public AnimationState ManualAnimation { get; set; } = AnimationState.Idle;
    public double Scale { get; set; } = 1;
    public bool FollowsCursor { get; set; } = true;
    public bool SessionSounds { get; set; } = true;
    public bool OrcaMessageSounds { get; set; } = true;
    public bool SoundsMuted { get; set; }
    public double ClickVolume { get; set; } = 1;
    public double AlertVolume { get; set; } = 1;
    public double NotificationCooldown { get; set; } = 5;
    public HashSet<AgentActivity> NotifiedActivities { get; set; } = [AgentActivity.Completed, AgentActivity.Approval, AgentActivity.Failed];
    public Dictionary<AgentActivity, AnimationState> SessionAnimations { get; set; } = [];
    public SessionRouting Routing { get; set; } = new();
    public Dictionary<string, PetPreferences> Pets { get; set; } = [];

    public PetPreferences Pet(string id) => Pets.GetValueOrDefault(id) ?? new();

    public AnimationState AnimationFor(AgentActivity? activity) => activity is { } value
        ? SessionAnimations.TryGetValue(value, out var state) ? state : value.DefaultAnimation() : AnimationState.Idle;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath)) return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new();
        }
        catch (JsonException)
        {
            // Keep the unreadable file; the next save would otherwise replace it.
            try { File.Copy(FilePath, FilePath + ".damaged", overwrite: true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            AtomicFile.Write(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // A briefly locked file must not interrupt the pets; the next change saves everything again.
            System.Diagnostics.Trace.WriteLine(error);
        }
    }
}
