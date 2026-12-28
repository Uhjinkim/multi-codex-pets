using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using MultiCodexPets.Core;
using SkiaSharp;

namespace MultiCodexPets.Tests;

public sealed class PetTests : IDisposable
{
    private readonly string home = Directory.CreateTempSubdirectory("pets").FullName;
    public void Dispose() => Directory.Delete(home, true);

    /// <summary>Each cell is filled with its row and column; its left half has a different blue value.</summary>
    private static byte[] Sheet(int rows, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(PetAtlas.Width, rows * PetAtlas.CellHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint())
            for (var index = 0; index < rows * 16; index++)
            {
                paint.Color = new SKColor((byte)(index / 16 * 20), (byte)(index % 16 / 2 * 30), index % 2 == 0 ? (byte)0 : (byte)255);
                canvas.DrawRect(index % 16 * 96, index / 16 * PetAtlas.CellHeight, 96, PetAtlas.CellHeight, paint);
            }
        using var data = bitmap.Encode(format, 100);
        return data.ToArray();
    }

    private string Pet(string folder, string manifest, int rows = 9, SKEncodedImageFormat format = SKEncodedImageFormat.Webp)
    {
        var path = Directory.CreateDirectory(Path.Combine(home, "pets", folder)).FullName;
        File.WriteAllText(Path.Combine(path, "pet.json"), manifest);
        File.WriteAllBytes(Path.Combine(path, "spritesheet.webp"), Sheet(rows, format));
        return path;
    }

    [Fact]
    public void LoadsBothVersionsAndRejectsBadPackages()
    {
        Pet("alpha", """{"displayName":" Alpha "}""");
        Pet("beta", """{"id":"b","spriteVersionNumber":2}""", rows: 11, format: SKEncodedImageFormat.Png);
        Pet("escape", """{"spritesheetPath":"../alpha/spritesheet.webp"}""");
        Pet("sibling", """{"spritesheetPath":"C:\\x.webp"}""");
        Pet("mismatch", """{"spriteVersionNumber":2}""");
        Pet("small", "{}", rows: 3);
        Pet("broken", "{");
        var pets = new PetPackageLoader(home).Load();
        Assert.Equal([("alpha", "Alpha", 1), ("beta", "b", 2)], pets.Select(pet => (pet.Id, pet.DisplayName, pet.Version)));
        Assert.Equal(["beta"], new PetPackageLoader(home).Load(new HashSet<string> { "alpha" }).Select(pet => pet.Id));
        Assert.NotNull(pets[0].SheetHash());
    }

    [Fact]
    public void DecodesAndMirrorsTheRequestedCell()
    {
        Pet("alpha", "{}", rows: 11);
        using var sheet = PetImages.Sheet(new PetPackageLoader(home).Load().Single())!;
        var cell = PetImages.Cell(sheet, new(10, 7));
        var last = (PetAtlas.CellWidth - 1) * 4;
        // WebP is lossy, so compare with a tolerance. Bytes are blue, green, red, alpha.
        Assert.InRange(cell[0], 0, 12);
        Assert.InRange(cell[last], 243, 255);
        Assert.InRange(cell[2], 188, 212);
        Assert.InRange(PetImages.Cell(sheet, new(10, 7), true)[0], 243, 255);
    }

    [Fact]
    public void ReadsBuiltInPetsFromTheCodexArchive()
    {
        var sheet = Sheet(9, SKEncodedImageFormat.Webp);
        var header = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { files = new { webview = new { files = new { assets = new { files =
            new Dictionary<string, object>
            {
                ["rocky-spritesheet-v4-x.webp"] = new { size = sheet.Length, offset = "3" },
                ["codex-spritesheet-v4-x.webp"] = new { size = sheet.Length, offset = "3" },
                ["other-spritesheet-v4-x.webp"] = new { size = sheet.Length, offset = "3" },
                ["dewey-spritesheet-v4-x.webp"] = new { size = int.MaxValue, offset = "3" },
            } } } } } }));
        var padded = (header.Length + 3) / 4 * 4;
        var archive = new byte[16 + padded + 3 + sheet.Length];
        BinaryPrimitives.WriteInt32LittleEndian(archive, 4);
        BinaryPrimitives.WriteInt32LittleEndian(archive.AsSpan(4), padded + 8);
        BinaryPrimitives.WriteInt32LittleEndian(archive.AsSpan(8), padded + 4);
        BinaryPrimitives.WriteInt32LittleEndian(archive.AsSpan(12), header.Length);
        header.CopyTo(archive, 16);
        sheet.CopyTo(archive, 16 + padded + 3);
        Directory.CreateDirectory(Path.Combine(home, "app", "resources"));
        File.WriteAllBytes(Path.Combine(home, "app", "resources", "app.asar"), archive);
        var pets = CodexDefaultPetLoader.Load(home);
        Assert.Equal(["codex-default-codex", "codex-default-rocky"], pets.Select(pet => pet.Id));
        using var decoded = PetImages.Sheet(pets[1]);
        Assert.NotNull(decoded);
        Assert.Empty(CodexDefaultPetLoader.Load(Path.Combine(home, "missing")));
    }

    [Theory]
    [InlineData(0, -100, 9, 0)]
    [InlineData(100, 0, 9, 4)]
    [InlineData(0, 100, 10, 0)]
    [InlineData(-100, 0, 10, 4)]
    [InlineData(-10, -100, 9, 0)]
    public void LookDirectionsUseDownwardScreenCoordinates(double x, double y, int row, int column) =>
        Assert.Equal(new AnimationFrame(row, column), PetAtlas.LookFrame(new(x, y), default, 20));

    [Fact]
    public void LookStopsNearTheCenter() => Assert.Null(PetAtlas.LookFrame(new(5, 5), default, 20));

    [Fact]
    public void DirectionLayoutSurvivesSavingAndRejectsInvalidMappings()
    {
        var layout = new PetDirectionLayout();
        layout.SwapRunningRows();
        layout.Swap(20, 28);
        layout.Mirror(28);
        layout.Swap(0, 16);
        var saved = JsonSerializer.Deserialize<SavedDirectionLayout>(JsonSerializer.Serialize(new SavedDirectionLayout("h", layout.Cells)))!;
        var loaded = PetDirectionLayout.From(saved.Cells)!;
        Assert.Equal(layout, loaded);
        Assert.Equal((new AnimationFrame(2, 3), false), loaded.Resolve(new(1, 3)));
        Assert.Equal((new AnimationFrame(9, 4), true), loaded.Resolve(new(10, 4)));
        Assert.Equal((new AnimationFrame(0, 1), false), loaded.Resolve(new(0, 1)));
        Assert.Null(PetDirectionLayout.From([new(99)]));
        Assert.Null(PetDirectionLayout.From([.. Enumerable.Range(0, 32).Select(index => new DirectionCell(31 - index))]));
    }

    [Fact]
    public void ShakeTriggersForTwoSecondsButStraightMovementDoesNot()
    {
        var tracker = new CursorShakeTracker();
        double[] shake = [0, 60, 0, 60, 0];
        for (var index = 0; index < shake.Length; index++)
            Assert.Equal(index == 4, tracker.Update(new(shake[index], 0), index * 0.1));
        for (var step = 5; step < 24; step++) Assert.True(tracker.Update(default, step * 0.1));
        Assert.False(tracker.Update(default, 2.41));
        for (var index = 0; index < 10; index++) Assert.False(tracker.Update(new(index * 40, 0), 3 + index * 0.1));
    }

    [Fact]
    public void DragDirectionIgnoresJitter()
    {
        var tracker = new DragDirectionTracker(0);
        Assert.Null(tracker.Update(3));
        Assert.Equal(AnimationState.RunningRight, tracker.Update(10));
        Assert.Equal(AnimationState.RunningRight, tracker.Update(7));
        Assert.Equal(AnimationState.RunningLeft, tracker.Update(5));
    }

    [Fact]
    public void LabelsFlipAtScreenEdges()
    {
        var screen = new PetRect(0, 0, 1000, 800);
        var above = new PetNameLabel { Position = LabelPosition.Above };
        Assert.Equal(new PetRect(75, 77, 150, 20), above.Frame(new(100, 100, 100, 100), 150, 20, screen));
        Assert.Equal(new PetRect(0, 113, 150, 20), above.Frame(new(0, 10, 100, 100), 150, 20, screen));
        Assert.Equal(677, (above with { Position = LabelPosition.Below }).Frame(new(100, 700, 100, 100), 150, 20, screen).Y);
        Assert.Equal(0x123456u, PetNameLabel.Rgb("123456", 0));
        Assert.Equal(7u, PetNameLabel.Rgb("+12345", 7));
    }

    [Fact]
    public void TimelinesMatchTheAtlasRows()
    {
        Assert.Equal([6, 8, 8, 4, 5, 8, 6, 6, 6], Enum.GetValues<AnimationState>().Select(state => AnimationTimeline.Frames(state).Length));
        Assert.All(Enum.GetValues<AnimationState>(), state =>
        {
            Assert.All(AnimationTimeline.Frames(state), frame => Assert.Equal((int)state, frame.Row));
            Assert.Single(AnimationTimeline.Frames(state, true));
        });
    }

    [Fact]
    public void SearchTermsAreEscaped()
    {
        Assert.Equal("https://www.myinstants.com/ko/search/?name=a%2Bb%20%26c", CatalogSearch.SoundUrl(" a+b &c "));
        Assert.Equal("https://codex-pets.net/#/?q=%ED%94%BC%EC%B9%B4%EC%B8%84", CatalogSearch.PetUrl("피카츄"));
        Assert.Equal("A B", PetPreferences.CleanName(" A \n B "));
        Assert.Null(PetPreferences.CleanName(" \n"));
    }

    [Fact]
    public void SettingsSurviveRestart()
    {
        var settings = new AppSettings { Mode = BehaviorMode.Walking, SessionAnimations = { [AgentActivity.Failed] = AnimationState.Jumping } };
        settings.NotifiedActivities.Remove(AgentActivity.Completed);
        settings.Routing = new() { Mode = RoutingMode.PerPet, SessionIdsByPet = { ["cat"] = "codex:a" } };
        var cat = new PetPreferences
        {
            Frame = new(-1200, 40, 80, 87), ScreenId = "monitor", CursorTracking = CursorTracking.WhenShaken,
            NameLabel = new() { Position = LabelPosition.Below, BackgroundOpacity = 0 },
        };
        settings.Pets["cat"] = cat;
        var loaded = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings, AppSettings.Json), AppSettings.Json)!;
        Assert.Equal(cat, loaded.Pet("cat"));
        Assert.Equal(new PetPreferences(), loaded.Pet("other"));
        Assert.Equal(BehaviorMode.Walking, loaded.Mode);
        Assert.Equal(AnimationState.Jumping, loaded.AnimationFor(AgentActivity.Failed));
        Assert.Equal(AnimationState.Waving, loaded.AnimationFor(AgentActivity.Completed));
        Assert.True(loaded.NotifiedActivities.SetEquals([AgentActivity.Approval, AgentActivity.Failed]));
        Assert.Equal("codex:a", loaded.Routing.SessionIdsByPet["cat"]);
        Assert.Null(loaded.SelectedPetIds);
    }

    private string Sound(string name, string content = "x")
    {
        var path = Path.Combine(home, name);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void SoundPoolsAreIndependentAndImportsNeverOverwrite()
    {
        var library = new PetSoundLibrary(home);
        string[] Names(PetSoundRole? role = null, string? key = null) => [.. library.Sounds("cat", role, key).Select(sound => Path.GetFileName(sound)!)];
        var click = library.Import(Sound("a.wav", "old"), "cat");
        library.Import(Sound("done.wav"), "cat", PetSoundRole.Notification);
        library.Import(Sound("message.wav"), "cat", PetSoundRole.Notification, OrcaMessageEvent.SoundKey);
        Assert.Equal(["a.wav"], Names(PetSoundRole.Click));
        Assert.Equal(["done.wav"], Names(PetSoundRole.Notification, "Completed"));
        Assert.Equal(["message.wav", "done.wav"], Names(PetSoundRole.Notification, OrcaMessageEvent.SoundKey));
        library.SetUsage(false, "done.wav", "cat", PetSoundRole.Notification, OrcaMessageEvent.SoundKey);
        Assert.Equal(["message.wav"], Names(PetSoundRole.Notification, OrcaMessageEvent.SoundKey));
        library.UseDefaultPool("cat", OrcaMessageEvent.SoundKey);
        Assert.Equal(["done.wav"], Names(PetSoundRole.Notification, OrcaMessageEvent.SoundKey));
        library.SetUsage(true, "done.wav", "cat", PetSoundRole.Click);
        Assert.Equal(["a.wav", "done.wav"], Names(PetSoundRole.Click));

        var second = library.Import(Sound("a.wav", "new"), "cat");
        Assert.NotEqual(click, second);
        Assert.Equal("old", File.ReadAllText(click));
        Assert.Equal(click, library.Import(click, "cat"));
        Assert.Equal("a.wav", Names()[0]);
        Assert.Equal("sound-hidden.wav", Path.GetFileName(library.Import(Sound(".hidden.wav"), "cat")));
        Assert.Throws<InvalidDataException>(() => library.Import(Sound("notes.txt"), "cat"));
        Assert.Throws<FileNotFoundException>(() => library.SetUsage(true, "../a.wav", "cat", PetSoundRole.Click));
        Assert.All(["", ".", "..", "../x", "a/b", @"a\b", "C:", "a\0b"], id => Assert.Null(library.Folder(id)));
    }

    [Fact]
    public void DamagedRoleFileIsNotOverwritten()
    {
        var library = new PetSoundLibrary(home);
        library.Import(Sound("a.wav"), "cat");
        var roles = Path.Combine(library.Folder("cat")!, ".sound-roles.json");
        File.WriteAllText(roles, "{");
        Assert.ThrowsAny<JsonException>(() => library.SetUsage(true, "a.wav", "cat", PetSoundRole.Click));
        Assert.Equal("{", File.ReadAllText(roles));
        Assert.Single(library.Sounds("cat", PetSoundRole.Click));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsUncompressedCafInEitherByteOrder(bool littleEndian)
    {
        using var stream = new MemoryStream();
        void Bytes(params byte[] bytes) => stream.Write(bytes);
        void Int(int value) { var bytes = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(bytes, value); Bytes(bytes); }
        void Chunk(string type, int size) { Bytes(Encoding.ASCII.GetBytes(type)); Int(0); Int(size); }
        Bytes(Encoding.ASCII.GetBytes("caff")); Int(0x00010000);
        Chunk("desc", 32);
        var rate = new byte[8]; BinaryPrimitives.WriteDoubleBigEndian(rate, 44100); Bytes(rate);
        Bytes(Encoding.ASCII.GetBytes("lpcm")); Int(littleEndian ? 2 : 0); Int(2); Int(1); Int(1); Int(16);
        Chunk("free", 2); Bytes(0, 0);
        Chunk("data", 6); Int(0); Bytes(littleEndian ? [1, 2] : [2, 1]);
        var path = Path.Combine(home, "a.caf");
        File.WriteAllBytes(path, stream.ToArray());
        var audio = PcmAudio.ReadCaf(path);
        Assert.Equal((44100, 1, 16, false), (audio.SampleRate, audio.Channels, audio.Bits, audio.IsFloat));
        Assert.Equal([1, 2], audio.Data);
        File.WriteAllBytes(path, stream.ToArray()[..60]);
        Assert.Throws<InvalidDataException>(() => PcmAudio.ReadCaf(path));
    }
}
