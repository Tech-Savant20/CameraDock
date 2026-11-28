using Windows.Devices.Enumeration;
using Windows.Media;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.Effects;

namespace CameraDock;

public interface IMicrophoneService
{
    Task<IReadOnlyList<DeviceChoice>> EnumerateAsync();
    Task<MicrophoneState> ReadAsync(string id);
}

public sealed class MicrophoneService : IMicrophoneService
{
    public async Task<IReadOnlyList<DeviceChoice>> EnumerateAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.AudioCapture);
        return devices.Select(d => new DeviceChoice(d.Id, d.Name)).ToArray();
    }

    // This API reports available stream processing. It cannot configure another
    // application's stream or a global OEM setting. Never advertise it as an on/off state.
    public Task<MicrophoneState> ReadAsync(string id) => Task.Run(() =>
    {
        var manager = AudioEffectsManager.CreateAudioCaptureEffectsManager(
            id, MediaCategory.Communications, AudioProcessing.Default);
        var effects = manager.GetAudioCaptureEffects().Select(e => e.AudioEffectType.ToString()).Distinct().ToArray();
        bool noise = effects.Any(e => e.Contains("NoiseSuppression", StringComparison.OrdinalIgnoreCase));
        return new MicrophoneState(noise
            ? "Driver reports noise suppression for communications audio. Manage its settings in Windows or your manufacturer's app."
            : "No noise suppression was reported for communications audio. Check Windows or your manufacturer's audio settings for additional options.", effects, noise);
    });
}
