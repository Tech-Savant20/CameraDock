using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Forms = System.Windows.Forms;

namespace CameraDock;

public partial class App : System.Windows.Application
{
    private Mutex? instance;
    private Forms.NotifyIcon? tray;
    private CameraService? camera;
    private MainWindow? panel;
    private bool quitting;
    private HwndSource? messageWindow;
    private static readonly uint ShowMessage = RegisterWindowMessage("CameraDock.ShowPanel.v1");

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--diagnose"))
        {
            await Diagnose(e.Args);
            Shutdown();
            return;
        }
        bool smoke = e.Args.Contains("--smoke-test");
        bool first = true;
        if (!smoke) instance = new Mutex(true, "Local\\CameraDock-" + Environment.UserName, out first);
        if (!first)
        {
            PostMessage(new nint(0xffff), ShowMessage, 0, 0);
            Shutdown();
            return;
        }
        camera = new CameraService();
        panel = new MainWindow(camera, new MicrophoneService(), Preferences.Load());
        messageWindow = new HwndSource(new HwndSourceParameters("CameraDock message receiver") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000) });
        messageWindow.AddHook((nint hwnd, int message, nint wparam, nint lparam, ref bool handled) =>
        {
            if ((uint)message == ShowMessage) { handled = true; Dispatcher.BeginInvoke(async () => await panel.ShowPanel()); }
            return 0;
        });
        tray = new Forms.NotifyIcon { Icon = CreateIcon(), Text = "CameraDock · camera & microphone controls", Visible = true };
        tray.MouseClick += async (_, args) =>
        {
            if (args.Button == Forms.MouseButtons.Left)
            {
                if (panel.IsVisible) await panel.HidePanel(); else await panel.ShowPanel();
            }
        };
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open CameraDock", null, async (_, _) => await panel.ShowPanel());
        menu.Items.Add("Camera settings", null, (_, _) => OpenSettings("ms-settings:camera"));
        menu.Items.Add("Sound settings", null, (_, _) => OpenSettings("ms-settings:sound"));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quit", null, async (_, _) => await Quit());
        tray.ContextMenuStrip = menu;
        if (!e.Args.Contains("--background")) await panel.ShowPanel();
        if (e.Args.Contains("--smoke-test"))
        {
            try
            {
                // Only for local UI validation: render the real capability view, without changing any device settings.
                var output = OutputPath(e.Args, "smoke.png");
                panel.UpdateLayout();
                var image = new RenderTargetBitmap((int)panel.ActualWidth, (int)panel.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                image.Render(panel);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var file = File.Create(output);
                encoder.Save(file);
            }
            finally { await Quit(); }
        }
    }

    private static void OpenSettings(string uri)
    {
        try { Preferences.OpenSettings(uri); }
        catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "CameraDock"); }
    }

    private static string OutputPath(string[] args, string filename)
    {
        int index = Array.IndexOf(args, "--output");
        string path = Path.GetFullPath(index >= 0 && index + 1 < args.Length ? args[index + 1] : filename);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private static async Task Diagnose(string[] args)
    {
        await using var camera = new CameraService();
        var microphone = new MicrophoneService();
        var cameraResults = new List<object>();
        var microphoneResults = new List<object>();
        try
        {
            foreach (var device in await camera.EnumerateAsync())
            {
                string operation = "Read camera capabilities";
                try
                {
                    var state = await camera.ReadAsync(device.Id);
                    operation = "Read saved background blur defaults";
                    ulong? savedFlags = await Task.Run(() => CameraDefaults.ReadBlurFlags(device.Id));
                    string previewCheck = "Not requested";
                    object? previewFailure = null;
                    if (args.Contains("--verify-preview"))
                    {
                        operation = "Verify live preview";
                        string previewOperation = "Start preview";
                        var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                        void OnFrame(System.Windows.Media.Imaging.BitmapSource _) => frame.TrySetResult();
                        camera.FrameReady += OnFrame;
                        try
                        {
                            await camera.StartPreviewAsync(device.Id);
                            previewOperation = "Wait for preview frame";
                            await frame.Task.WaitAsync(TimeSpan.FromSeconds(10));
                            previewOperation = "Stop preview";
                            await camera.StopPreviewAsync();
                            previewOperation = "Reopen camera after preview";
                            await camera.ReadAsync(device.Id);
                            previewCheck = "Received a live frame, stopped preview, and reopened the camera successfully.";
                        }
                        catch (Exception ex)
                        {
                            previewCheck = "FAILED: " + CameraDock.MainWindow.FriendlyError(ex);
                            previewFailure = new { FailedAt = CameraOperation.FailedAt(ex) ?? previewOperation, HResult = $"0x{ex.HResult:X8}", Detail = ex.ToString() };
                        }
                        finally { camera.FrameReady -= OnFrame; await camera.StopPreviewAsync(); }
                    }
                    operation = "Inspect camera formats";
                    object? formats = args.Contains("--inspect-formats") ? await camera.InspectFormatsAsync(device.Id) : null;
                    object? softwareZoomTrial = null;
                    if (args.Contains("--exercise-software-zoom"))
                    {
                        try { softwareZoomTrial = await LaptopTrial.Exercise(camera, device.Id); }
                        catch (Exception ex) { softwareZoomTrial = new { Failed = true, Error = CameraDock.MainWindow.FriendlyError(ex), HResult = $"0x{ex.HResult:X8}", FailedAt = CameraOperation.FailedAt(ex) ?? "Exercise software zoom", Detail = ex.ToString() }; }
                    }
                    cameraResults.Add(new { device.Name, State = state, SavedBlurFlags = savedFlags, DefaultSettingsApi = "Read succeeded", PreviewCheck = previewCheck, PreviewFailure = previewFailure, Formats = formats, SoftwareZoomTrial = softwareZoomTrial });
                }
                catch (Exception ex) { cameraResults.Add(new { device.Name, Error = CameraDock.MainWindow.FriendlyError(ex), HResult = $"0x{ex.HResult:X8}", FailedAt = CameraOperation.FailedAt(ex) ?? operation, Detail = ex.ToString() }); }
            }
        }
        catch (Exception ex) { cameraResults.Add(new { Error = CameraDock.MainWindow.FriendlyError(ex) }); }
        try
        {
            foreach (var device in await microphone.EnumerateAsync())
            {
                try { microphoneResults.Add(new { device.Name, State = await microphone.ReadAsync(device.Id) }); }
                catch (Exception ex) { microphoneResults.Add(new { device.Name, Error = CameraDock.MainWindow.FriendlyError(ex) }); }
            }
        }
        catch (Exception ex) { microphoneResults.Add(new { Error = CameraDock.MainWindow.FriendlyError(ex) }); }
        var report = new { Timestamp = DateTimeOffset.Now, Windows = Environment.OSVersion.VersionString, Cameras = cameraResults, Microphones = microphoneResults };
        await File.WriteAllTextAsync(OutputPath(args, "diagnostics.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }

    public async Task Quit()
    {
        if (quitting) return;
        quitting = true;
        if (tray != null) { tray.Visible = false; tray.Icon?.Dispose(); tray.ContextMenuStrip?.Dispose(); tray.Dispose(); tray = null; }
        try { if (camera != null) await camera.DisposeAsync(); }
        finally { panel?.CloseForExit(); Shutdown(); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        messageWindow?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }

    private static Icon CreateIcon()
    {
        using var bitmap = new Bitmap(32, 32);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        graphics.Clear(Color.Transparent);
        using var body = new SolidBrush(Color.FromArgb(138, 223, 197));
        using var lens = new SolidBrush(Color.FromArgb(23, 30, 45));
        graphics.FillRoundedRectangle(body, new Rectangle(3, 8, 23, 19), new System.Drawing.Size(5, 5));
        graphics.FillRectangle(body, 10, 5, 10, 5);
        graphics.FillEllipse(lens, 9, 12, 11, 11);
        graphics.FillEllipse(body, 12, 15, 5, 5);
        nint handle = bitmap.GetHicon();
        try { return (Icon)Icon.FromHandle(handle).Clone(); }
        finally { DestroyIcon(handle); }
    }
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")] private static extern bool PostMessage(nint hwnd, uint message, nint wparam, nint lparam);
}
