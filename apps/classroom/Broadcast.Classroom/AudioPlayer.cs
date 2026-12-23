using static Broadcast.Core.RelayText;
using Broadcast.Core;
using NAudio.Wave;

namespace Broadcast.Classroom;

internal sealed class AudioPlayer(bool speech = false) : IAudioPlayer
{
    public async Task PlayAsync(byte[] audio, Action started, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException(L("音频播放需要 Windows"));
        using var stream = new MemoryStream(audio, false);
        using var reader = new WaveFileReader(stream);
        using var output = new WaveOutEvent();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, args) =>
        {
            if (args.Exception is not null) completion.TrySetException(args.Exception);
            else completion.TrySetResult();
        };
        if (speech)
        {
            var samples = NAudio.Wave.WaveExtensionMethods.ToSampleProvider(reader);
            var gain = new NAudio.Wave.SampleProviders.VolumeSampleProvider(samples)
            {
                Volume = Math.Clamp(RelayProfile.Load().Volume, 0, 100) / 100f,
            };
            output.Init(new NAudio.Wave.SampleProviders.SampleToWaveProvider16(gain));
        }
        else output.Init(reader);
        ct.ThrowIfCancellationRequested();
        output.Play(); started();
        using var cancel = ct.Register(output.Stop);
        await completion.Task.WaitAsync(reader.TotalTime + TimeSpan.FromSeconds(5), ct);
        ct.ThrowIfCancellationRequested();
        if (reader.Position < reader.Length) throw new IOException(L("语音播放提前停止"));
    }
}
