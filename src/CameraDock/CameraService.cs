using Windows.Devices.Enumeration;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.Devices;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CameraDock;

public interface ICameraService : IAsyncDisposable
{
    Task<IReadOnlyList<DeviceChoice>> EnumerateAsync();
    Task<CameraState> ReadAsync(string id);
    Task SetBlurAsync(string id, bool enabled);
    Task SetControlAsync(string id, string control, double value);
    Task SetSoftwareCropAsync(string id, SoftwareCrop crop);
    Task ResetFramingAsync(string id);
    Task StartPreviewAsync(string id);
    Task StopPreviewAsync();
    event Action<BitmapSource>? FrameReady;
    event Action<string>? PreviewFailed;
}

public sealed class CameraService : ICameraService
{
    private readonly SemaphoreSlim gate = new(1);
    private MediaCapture? preview;
    private MediaFrameReader? reader;
    private string? previewId;
    private int processingFrame;
    public event Action<BitmapSource>? FrameReady;
    public event Action<string>? PreviewFailed;

    public async Task<IReadOnlyList<DeviceChoice>> EnumerateAsync()
    {
        var devices = await DeviceInformation.FindAllAsync(DeviceClass.VideoCapture);
        return devices.Select(x => new DeviceChoice(x.Id, x.Name)).ToArray();
    }

    private static async Task<MediaCapture> OpenAsync(string id)
    {
        var capture = new MediaCapture();
        try
        {
            await capture.InitializeAsync(new MediaCaptureInitializationSettings
            {
                VideoDeviceId = id,
                StreamingCaptureMode = StreamingCaptureMode.Video,
                SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                MemoryPreference = MediaCaptureMemoryPreference.Cpu
            });
            return capture;
        }
        catch (Exception error)
        {
            CameraOperation.RecordFailure(error, "Initialize camera (MediaCapture.InitializeAsync)");
            capture.Dispose();
            throw;
        }
    }

    // Serialize native calls, and don't hold the device between operations unless preview is open.
    private Task<T> WithCamera<T>(string id, Func<MediaCapture, T> operation) => Task.Run(async () =>
    {
        await gate.WaitAsync();
        MediaCapture? temporary = null;
        try
        {
            var capture = previewId == id && preview != null ? preview : (temporary = await OpenAsync(id));
            return operation(capture);
        }
        finally { temporary?.Dispose(); gate.Release(); }
    });

    public Task<CameraState> ReadAsync(string id) => WithCamera(id, capture =>
    {
        var controller = CameraOperation.Run("Get video device controller", () => capture.VideoDeviceController);
        var blur = CameraOperation.Run("Read background blur capability", () => ReadBlur(controller));
        if (blur.Supported && previewId != id && CameraOperation.Run("Read saved background blur", () => CameraDefaults.ReadBlurFlags(id)) is ulong saved)
            blur = blur with { Enabled = (saved & 1) != 0, Flags = saved };
        var softwareCrop = CameraOperation.Run("Read CameraDock software zoom property", () => ReadSoftwareCrop(controller));
        if (softwareCrop != null && previewId != id && CameraOperation.Run("Read saved software zoom", () => CameraDefaults.ReadCustom(id, SoftwareCrop.PropertySet, 0)) is byte[] savedCrop)
            softwareCrop = CameraOperation.Run("Decode saved software zoom", () => SoftwareCrop.FromBytes(savedCrop));
        return new CameraState(blur,
            CameraOperation.Run("Read hardware zoom capability", () => Range(controller.Zoom)),
            CameraOperation.Run("Read hardware pan capability", () => Range(controller.Pan)),
            CameraOperation.Run("Read hardware tilt capability", () => Range(controller.Tilt)), softwareCrop);
    });

    private static SoftwareCrop? ReadSoftwareCrop(VideoDeviceController controller)
    {
        var result = controller.GetDevicePropertyByExtendedId(CameraProperty.Request(SoftwareCrop.PropertySet, 0, 1), 24);
        if (result.Status == VideoDeviceControllerGetDevicePropertyStatus.NotSupported) return null;
        if (result.Status != VideoDeviceControllerGetDevicePropertyStatus.Success)
            throw new InvalidOperationException($"Could not query CameraDock software zoom ({result.Status}).");
        return result.Value is byte[] data ? SoftwareCrop.FromBytes(data) : null;
    }

    public Task SetSoftwareCropAsync(string id, SoftwareCrop crop) => SetSoftwareCropCoreAsync(id, crop, true);

    // Laptop trials exercise the real device control without leaving a new saved
    // Windows camera default after the temporary extension has been removed.
    internal Task SetSoftwareCropForTrialAsync(string id, SoftwareCrop crop) => SetSoftwareCropCoreAsync(id, crop, false);

    private Task SetSoftwareCropCoreAsync(string id, SoftwareCrop crop, bool persist) => WithCamera(id, capture =>
    {
        crop.Validate();
        var controller = capture.VideoDeviceController;
        if (ReadSoftwareCrop(controller) == null) throw new NotSupportedException("The CameraDock driver extension is not installed on this camera.");
        var payload = crop.ToBytes();
        var result = controller.SetDevicePropertyByExtendedId(CameraProperty.Request(SoftwareCrop.PropertySet, 0, 2), payload);
        if (result != VideoDeviceControllerSetDevicePropertyStatus.Success)
            throw new InvalidOperationException($"The camera processing extension rejected the crop ({result}). It requires uncompressed NV12, YUY2, or RGB32 video.");
        if (ReadSoftwareCrop(controller) != crop) throw new InvalidOperationException("The extension did not retain the requested crop.");
        if (persist) CameraDefaults.SaveCustom(id, SoftwareCrop.PropertySet, 0, payload);
        return true;
    });

    public Task<object> InspectFormatsAsync(string id) => WithCamera<object>(id, capture =>
        capture.FrameSources.Values.Select(source => new
        {
            Stream = source.Info.MediaStreamType.ToString(), Kind = source.Info.SourceKind.ToString(),
            Formats = source.SupportedFormats.Select(f => new { f.Subtype, f.VideoFormat.Width, f.VideoFormat.Height, Fps = (double)f.FrameRate.Numerator / f.FrameRate.Denominator }).ToArray()
        }).ToArray());

    private static ControlRange Range(MediaDeviceControl control)
    {
        var c = control.Capabilities;
        if (!c.Supported || !control.TryGetValue(out double value)) return new(false);
        return new(true, c.Min, c.Max, c.Step, c.Default, value);
    }

    private static BlurState ReadBlur(VideoDeviceController controller)
    {
        var result = controller.GetDevicePropertyByExtendedId(
            CameraProperty.Request(CameraProperty.ExtendedSet, CameraProperty.BackgroundSegmentation, 1), null);
        if (result.Status == VideoDeviceControllerGetDevicePropertyStatus.NotSupported) return new(false, false);
        if (result.Status != VideoDeviceControllerGetDevicePropertyStatus.Success)
            throw new InvalidOperationException($"Could not query background blur ({result.Status}).");
        return result.Value is byte[] bytes ? CameraProperty.ReadBlur(bytes) : new(false, false);
    }

    public Task SetBlurAsync(string id, bool enabled) => WithCamera(id, capture =>
    {
        var controller = capture.VideoDeviceController;
        var current = ReadBlur(controller);
        if (!current.Supported) throw new NotSupportedException("This camera driver does not expose background blur.");
        ulong flags = (current.Flags & ~5UL) | (enabled ? 1UL : 0UL);
        var result = controller.SetDevicePropertyByExtendedId(
            CameraProperty.Request(CameraProperty.ExtendedSet, CameraProperty.BackgroundSegmentation, 2),
            CameraProperty.BlurPayload(flags));
        if (result != VideoDeviceControllerSetDevicePropertyStatus.Success)
            throw new InvalidOperationException($"The camera could not change blur ({result}).");
        if (ReadBlur(controller).Enabled != enabled)
            throw new InvalidOperationException("The camera did not retain the requested blur setting.");
        try { CameraDefaults.SaveBlur(id, flags); }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Blur changed for the current session, but Windows could not save the default. Use Camera settings to save it. " + ex.Message, ex);
        }
        return true;
    });

    private static MediaDeviceControl Control(VideoDeviceController device, string name) => name switch
    {
        "Zoom" => device.Zoom, "Pan" => device.Pan, "Tilt" => device.Tilt,
        _ => throw new ArgumentException("Unknown camera control.", nameof(name))
    };

    public Task SetControlAsync(string id, string control, double value) => WithCamera(id, capture =>
    {
        var deviceControl = Control(capture.VideoDeviceController, control);
        var range = Range(deviceControl);
        if (!range.Supported) throw new NotSupportedException($"{control} is unavailable on this camera.");
        if (!deviceControl.TrySetValue(range.Normalize(value)))
            throw new InvalidOperationException($"The camera rejected the {control.ToLowerInvariant()} setting.");
        if (!deviceControl.TryGetValue(out var actual) || Math.Abs(actual - range.Normalize(value)) > Math.Max(range.Step, 0.001) / 2)
            throw new InvalidOperationException($"The camera did not retain the {control.ToLowerInvariant()} setting.");
        return true;
    });

    public Task ResetFramingAsync(string id) => WithCamera(id, capture =>
    {
        foreach (string name in new[] { "Zoom", "Pan", "Tilt" })
        {
            var control = Control(capture.VideoDeviceController, name);
            var range = Range(control);
            if (range.Supported && !control.TrySetValue(range.Default))
                throw new InvalidOperationException($"Could not reset {name.ToLowerInvariant()}.");
        }
        return true;
    });

    public Task StartPreviewAsync(string id) => Task.Run(async () =>
    {
        await gate.WaitAsync();
        try
        {
            await StopPreviewCore();
            preview = await OpenAsync(id);
            preview.Failed += CaptureFailed;
            previewId = id;
            var source = preview.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color && s.Info.MediaStreamType == MediaStreamType.VideoPreview)
                ?? preview.FrameSources.Values.FirstOrDefault(s => s.Info.SourceKind == MediaFrameSourceKind.Color);
            if (source == null) throw new NotSupportedException("This camera does not expose a color preview stream.");
            reader = await preview.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
            reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
            reader.FrameArrived += FrameArrived;
            var status = await reader.StartAsync();
            if (status != MediaFrameReaderStartStatus.Success) throw new InvalidOperationException($"Preview could not start ({status}).");
        }
        catch { await StopPreviewCore(); throw; }
        finally { gate.Release(); }
    });

    private void CaptureFailed(MediaCapture sender, MediaCaptureFailedEventArgs args) => PreviewFailed?.Invoke(args.Message);

    private void FrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        if (Interlocked.Exchange(ref processingFrame, 1) != 0) return;
        try
        {
            using var frame = sender.TryAcquireLatestFrame();
            using var bitmap = frame?.VideoMediaFrame?.SoftwareBitmap;
            if (bitmap == null) return;
            using var converted = SoftwareBitmap.Convert(bitmap, BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
            int stride = checked(converted.PixelWidth * 4);
            var buffer = new Windows.Storage.Streams.Buffer(checked((uint)(stride * converted.PixelHeight)));
            converted.CopyToBuffer(buffer);
            byte[] pixels = new byte[buffer.Length];
            using (var dataReader = DataReader.FromBuffer(buffer)) dataReader.ReadBytes(pixels);
            var image = BitmapSource.Create(converted.PixelWidth, converted.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            image.Freeze();
            FrameReady?.Invoke(image);
        }
        catch (Exception ex) { PreviewFailed?.Invoke("Preview stopped: " + ex.Message); }
        finally { Volatile.Write(ref processingFrame, 0); }
    }

    public Task StopPreviewAsync() => Task.Run(async () =>
    {
        await gate.WaitAsync();
        try { await StopPreviewCore(); } finally { gate.Release(); }
    });

    private async Task StopPreviewCore()
    {
        try
        {
            if (reader != null)
            {
                reader.FrameArrived -= FrameArrived;
                try { await reader.StopAsync(); } finally { reader.Dispose(); reader = null; }
            }
        }
        finally
        {
            if (preview != null) { preview.Failed -= CaptureFailed; preview.Dispose(); preview = null; }
            previewId = null;
        }
    }
    public async ValueTask DisposeAsync() => await StopPreviewAsync();
}
