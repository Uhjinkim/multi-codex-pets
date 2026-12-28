using System.IO;
using System.Runtime.InteropServices;
using MultiCodexPets.Core;
using NAudio;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace MultiCodexPets;

/// <summary>Plays one file. Create and use on the UI thread.</summary>
internal sealed class SoundPlayer : IDisposable
{
    private readonly WaveStream source;
    private readonly VolumeSampleProvider volume;
    private readonly WaveOutEvent output = new();
    private bool disposed;

    /// <summary>Raised on the UI thread when playback ends by itself.</summary>
    public event Action? Finished;
    public double Volume { set => volume.Volume = (float)value; }

    private SoundPlayer(string path, double level)
    {
        source = Open(path);
        volume = new(source.ToSampleProvider()) { Volume = (float)level };
        output.PlaybackStopped += (_, _) => { if (!disposed) Finished?.Invoke(); };
    }

    /// <returns>Null when the file or audio device cannot be used.</returns>
    public static SoundPlayer? Play(string path, double level)
    {
        SoundPlayer? player = null;
        try
        {
            player = new(path, level);
            player.output.Init(player.volume, convertTo16Bit: true);
            player.output.Play();
            return player;
        }
        catch (Exception error) when (IsAudioError(error))
        {
            player?.Dispose();
            return null;
        }
    }

    public static bool CanRead(string path)
    {
        try
        {
            using var stream = Open(path);
            return stream.ToSampleProvider().Read(new float[4096 * stream.WaveFormat.Channels], 0, 4096 * stream.WaveFormat.Channels) > 0;
        }
        catch (Exception error) when (IsAudioError(error)) { return false; }
    }

    private static WaveStream Open(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".aif" or ".aiff": return new AiffFileReader(path);
            case ".caf":
                var audio = PcmAudio.ReadCaf(path);
                var format = audio.IsFloat ? WaveFormat.CreateIeeeFloatWaveFormat(audio.SampleRate, audio.Channels)
                    : new WaveFormat(audio.SampleRate, audio.Bits, audio.Channels);
                return new RawSourceWaveStream(new MemoryStream(audio.Data), format);
            case ".wav":
                var wave = new WaveFileReader(path);
                if (wave.WaveFormat.Encoding is WaveFormatEncoding.Pcm or WaveFormatEncoding.IeeeFloat) return wave;
                wave.Dispose();
                goto default;
            default: return new MediaFoundationReader(path);
        }
    }

    private static bool IsAudioError(Exception error) => error is IOException or UnauthorizedAccessException or InvalidDataException
        or FormatException or ArgumentException or InvalidOperationException or NotSupportedException or MmException or ExternalException
        or DllNotFoundException or IndexOutOfRangeException;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        output.Dispose();
        source.Dispose();
    }
}

/// <summary>Serializes alerts so several pets do not speak over each other.</summary>
internal sealed class SessionSoundNotifier
{
    private readonly List<(string Pet, List<string> Sounds, string Key)> pending = [];
    private readonly Func<string, double> volumeFor;
    private SoundPlayer? player;
    private string? playingPet;

    public SessionSoundNotifier(Func<string, double> volumeFor) => this.volumeFor = volumeFor;

    /// <param name="key">A pet's newer alert replaces its pending alert with the same key.</param>
    public void Enqueue(string pet, List<string> sounds, string key = "")
    {
        if (sounds.Count == 0 || volumeFor(pet) <= 0) return;
        pending.RemoveAll(item => item.Pet == pet && item.Key == key);
        pending.Add((pet, sounds, key));
        PlayNext();
    }

    public void UpdateVolumes()
    {
        pending.RemoveAll(item => volumeFor(item.Pet) <= 0);
        if (playingPet is null) return;
        var volume = volumeFor(playingPet);
        if (volume > 0) player!.Volume = volume;
        else Next();
    }

    public void Stop()
    {
        pending.Clear();
        Next();
    }

    private void Next()
    {
        player?.Dispose();
        player = null;
        playingPet = null;
        PlayNext();
    }

    private void PlayNext()
    {
        while (player is null && pending.Count > 0)
        {
            var next = pending[0];
            pending.RemoveAt(0);
            foreach (var sound in next.Sounds.Shuffle())
            {
                if (SoundPlayer.Play(sound, volumeFor(next.Pet)) is not { } started) continue;
                player = started;
                playingPet = next.Pet;
                started.Finished += Next;
                break;
            }
        }
    }
}
