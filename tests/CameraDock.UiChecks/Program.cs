using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media.Imaging;
using System.Xml.Linq;
using CameraDock;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var styles = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppStyles.xaml"));
        var elements = styles.Root!.Elements().Single().Elements();
        app.Resources = (ResourceDictionary)XamlReader.Parse("<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">" + string.Join("", elements) + "</ResourceDictionary>");
        int exit = 1;
        app.Startup += async (_, _) =>
        {
            try { await Checks(); exit = 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); }
            finally { app.Shutdown(); }
        };
        app.Run();
        return exit;
    }

    private static async Task Checks()
    {
        var camera = new FakeCamera();
        var microphone = new FakeMicrophone();
        var path = Path.Combine(Path.GetTempPath(), "CameraDock-checks-" + Guid.NewGuid(), "preferences.json");
        var window = new CameraDock.MainWindow(camera, microphone, new Preferences(path));
        T Control<T>(string name) where T : FrameworkElement => (T)window.FindName(name);
        void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }
        async Task Idle() { await Wait(() => Control<StackPanel>("ControlsPanel").IsEnabled); }
        void Click(string name) => Control<Button>(name).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        try
        {
            await window.ShowPanel();
            Assert(camera.Writes == 0, "Opening the panel changed device settings.");
            Assert(!Control<CheckBox>("BlurToggle").IsEnabled, "Unsupported blur was enabled.");
            Assert(!Control<Slider>("SoftwareZoom").IsEnabled && Control<TextBlock>("SoftwareZoomDescription").Text.Contains("extension"), "Missing extension was not explained.");
            Assert(Control<StackPanel>("FramingControls").Visibility == Visibility.Collapsed, "Unsupported framing was shown.");
            Console.WriteLine("PASS Opening panel probes capabilities without writes");

            camera.ReadError = new UnauthorizedAccessException();
            Click("RefreshButton"); await Idle();
            Assert(Control<TextBlock>("Status").Text.Contains("denied"), "Access denied was not explained.");
            Assert(microphone.Reads >= 2, "Camera failure prevented microphone discovery.");
            camera.ReadError = null;
            Click("RefreshButton"); await Idle();
            Console.WriteLine("PASS Device errors recover and do not block microphone inspection");

            Click("PreviewButton"); await Idle();
            Assert(camera.PreviewActive, "Preview did not start.");
            Control<ComboBox>("Cameras").SelectedIndex = 1; await Idle();
            Assert(!camera.PreviewActive, "Switching cameras retained preview resources.");
            Assert(Control<CheckBox>("BlurToggle").IsEnabled, "Supported blur was not enabled after camera switch.");
            Assert(Control<Slider>("Zoom").IsEnabled, "Supported zoom was not enabled after camera switch.");
            Console.WriteLine("PASS Camera switching releases preview and refreshes capabilities");

            var blur = Control<CheckBox>("BlurToggle");
            blur.IsChecked = true;
            blur.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Idle();
            Assert(camera.Blur && camera.Writes == 1, "Blur control did not issue one explicit write.");
            camera.RejectWrite = true;
            blur.IsChecked = false;
            blur.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Idle();
            Assert(blur.IsChecked == true, "Rejected blur change was displayed as applied.");
            Assert(Control<TextBlock>("Status").Text.Contains("rejected"), "Rejected change did not report its error.");
            Console.WriteLine("PASS Explicit blur writes read back state and recover rejected changes");

            camera.RejectWrite = false;
            camera.ZoomValue = 20;
            Click("ResetButton"); await Idle();
            Assert(camera.ZoomValue == 1, "Reset did not restore the driver default.");
            Click("PreviewButton"); await Idle();
            await window.HidePanel();
            Assert(!camera.PreviewActive && !window.IsVisible, "Hiding the tray panel did not release the preview.");
            Console.WriteLine("PASS Reset and hiding the panel release resources correctly");

            camera.CropEnabled = true;
            await window.ShowPanel();
            Assert(Control<Slider>("SoftwareZoom").IsEnabled, "Installed extension did not enable software zoom.");
            Control<Slider>("SoftwareZoom").Value = 2;
            await Task.Delay(300); await Idle();
            Assert(camera.Crop.Zoom == 2 && Control<Slider>("SoftwareZoom").Value == 2, "Software zoom was not applied and read back.");
            camera.RejectWrite = true;
            Control<Slider>("SoftwareZoom").Value = 3;
            await Task.Delay(300); await Idle();
            Assert(Control<Slider>("SoftwareZoom").Value == 2, "Rejected crop was displayed as applied.");
            camera.RejectWrite = false;
            Console.WriteLine("PASS Extension detection and software zoom readback recover failed writes");
            Click("ResetSoftwareZoom"); await Idle();
            Assert(camera.Crop == new SoftwareCrop(), "Software reset did not restore the full frame and center.");
            Assert(File.ReadAllText(path).Contains("Crops"), "Per-camera crop preference was not saved.");
            Console.WriteLine("PASS Software reset and per-camera persistence");

            camera.DevicesPresent = false;
            await window.ShowPanel();
            Assert(!Control<Button>("PreviewButton").IsEnabled, "Disconnected camera still offers preview.");
            Assert(!Control<CheckBox>("BlurToggle").IsEnabled, "Disconnected camera still offers blur.");
            Console.WriteLine("PASS Disconnection removes stale camera controls");
        }
        finally
        {
            await window.HidePanel();
            window.CloseForExit();
            await camera.DisposeAsync();
            if (File.Exists(path)) File.Delete(path);
            string directory = Path.GetDirectoryName(path)!;
            if (Directory.Exists(directory)) Directory.Delete(directory);
        }
        Console.WriteLine("8 UI checks passed.");
    }

    private static async Task Wait(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!done())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The UI operation did not complete.");
            await Task.Delay(10);
        }
    }
}

internal sealed class FakeMicrophone : IMicrophoneService
{
    public int Reads;
    public Task<IReadOnlyList<DeviceChoice>> EnumerateAsync() => Task.FromResult<IReadOnlyList<DeviceChoice>>([new("mic", "Test microphone")]);
    public Task<MicrophoneState> ReadAsync(string id) { Reads++; return Task.FromResult(new MicrophoneState("Driver managed", ["NoiseSuppression"], true)); }
}

internal sealed class FakeCamera : ICameraService
{
    public bool DevicesPresent = true, PreviewActive, Blur, RejectWrite;
    public bool CropEnabled;
    public SoftwareCrop Crop = new();
    public double ZoomValue = 1;
    public int Writes;
    public Exception? ReadError;
    public event Action<BitmapSource>? FrameReady { add { } remove { } }
    public event Action<string>? PreviewFailed { add { } remove { } }
    public Task<IReadOnlyList<DeviceChoice>> EnumerateAsync() => Task.FromResult<IReadOnlyList<DeviceChoice>>(DevicesPresent ? [new("unsupported", "Basic camera"), new("supported", "Effects camera")] : []);
    public Task<CameraState> ReadAsync(string id)
    {
        if (ReadError != null) throw ReadError;
        bool supported = id == "supported";
        return Task.FromResult(new CameraState(new(supported, Blur), new(supported, 1, 30, 1, 1, ZoomValue), new(supported, -90, 90, 5), new(false), CropEnabled && supported ? Crop : null));
    }
    public Task SetBlurAsync(string id, bool enabled)
    {
        if (RejectWrite) throw new InvalidOperationException("Driver rejected change.");
        Writes++; Blur = enabled; return Task.CompletedTask;
    }
    public Task SetControlAsync(string id, string control, double value) { Writes++; ZoomValue = value; return Task.CompletedTask; }
    public Task SetSoftwareCropAsync(string id, SoftwareCrop crop) { if (RejectWrite) throw new InvalidOperationException("Driver rejected crop."); Writes++; Crop = crop; return Task.CompletedTask; }
    public Task ResetFramingAsync(string id) { Writes++; ZoomValue = 1; return Task.CompletedTask; }
    public Task StartPreviewAsync(string id) { PreviewActive = true; return Task.CompletedTask; }
    public Task StopPreviewAsync() { PreviewActive = false; return Task.CompletedTask; }
    public ValueTask DisposeAsync() { PreviewActive = false; return ValueTask.CompletedTask; }
}
