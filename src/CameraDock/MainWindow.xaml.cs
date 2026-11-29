using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CameraDock;

public partial class MainWindow : Window
{
    private readonly ICameraService camera;
    private readonly IMicrophoneService microphone;
    private readonly Preferences preferences;
    private bool updating, busy, previewOpen, allowClose;
    private int pendingFrame, previewFailure;
    private readonly DispatcherTimer sliderDelay = new() { Interval = TimeSpan.FromMilliseconds(220) };
    private string? pendingControl;
    private double pendingValue;
    private SoftwareCrop? currentCrop;
    private Point? cropDrag;
    private readonly DispatcherTimer cropDelay = new() { Interval = TimeSpan.FromMilliseconds(180) };
    public MainWindow(ICameraService camera, IMicrophoneService microphone, Preferences preferences)
    {
        this.camera = camera;
        this.microphone = microphone;
        this.preferences = preferences;
        InitializeComponent();
        StartupToggle.IsChecked = Preferences.LaunchAtSignIn;
        sliderDelay.Tick += async (_, _) =>
        {
            sliderDelay.Stop();
            if (pendingControl is { } name && Cameras.SelectedItem is DeviceChoice device)
                await Run(async () => { await camera.SetControlAsync(device.Id, name, pendingValue); await ReadCamera(); }, "Framing updated.");
            pendingControl = null;
        };
        cropDelay.Tick += async (_, _) => await ApplyCrop();
        camera.FrameReady += image =>
        {
            if (Interlocked.Exchange(ref pendingFrame, 1) != 0) return;
            Dispatcher.BeginInvoke(() =>
            {
                try { if (previewOpen) { PreviewImage.Source = image; PreviewLabel.Visibility = Visibility.Collapsed; } }
                finally { Volatile.Write(ref pendingFrame, 0); }
            }, DispatcherPriority.Render);
        };
        camera.PreviewFailed += message =>
        {
            if (Interlocked.Exchange(ref previewFailure, 1) != 0) return;
            Dispatcher.BeginInvoke(async () =>
            {
                await Run(StopPreview);
                Status.Text = message;
                Volatile.Write(ref previewFailure, 0);
            });
        };
        Closing += (_, e) => { if (!allowClose) { e.Cancel = true; _ = HidePanel(); } };
    }

    public async Task ShowPanel()
    {
        Show();
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position).WorkingArea;
        var transform = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var topLeft = transform.Transform(new Point(screen.Left, screen.Top));
        var bottomRight = transform.Transform(new Point(screen.Right, screen.Bottom));
        Height = Math.Min(800, bottomRight.Y - topLeft.Y - 24);
        Left = bottomRight.X - Width - 12;
        Top = bottomRight.Y - Height - 12;
        Activate();
        await Run(RefreshDevices);
    }

    private async Task Run(Func<Task> work, string? success = null)
    {
        if (busy) return;
        busy = true;
        ControlsPanel.IsEnabled = false;
        Status.Text = "Checking devices…";
        try { await work(); Status.Text = success ?? (previewOpen ? "Preview active · close it to release the camera" : "Ready · camera released"); }
        catch (Exception ex)
        {
            Status.Text = FriendlyError(ex);
        }
        finally { busy = false; ControlsPanel.IsEnabled = true; }
    }

    public static string FriendlyError(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "Device access was denied. Check Windows camera and microphone privacy settings.",
        _ when (uint)ex.HResult is 0x80070020 or 0xC00D3704 or 0xC00DABE0 => "The camera is busy or unavailable. Close its preview in other apps, then refresh.",
        _ => ex.Message
    };

    private async Task RefreshDevices()
    {
        sliderDelay.Stop();
        cropDelay.Stop();
        await StopPreview();
        var cameras = await camera.EnumerateAsync();
        var microphones = await microphone.EnumerateAsync();
        updating = true;
        try
        {
            Cameras.ItemsSource = cameras;
            Cameras.SelectedItem = cameras.FirstOrDefault(d => d.Id == preferences.CameraId) ?? cameras.FirstOrDefault();
            Microphones.ItemsSource = microphones;
            Microphones.SelectedItem = microphones.FirstOrDefault(d => d.Id == preferences.MicrophoneId) ?? microphones.FirstOrDefault();
        }
        finally { updating = false; }
        // Failure of one device must not prevent the other device from being inspected.
        var errors = new List<string>();
        try { await ReadCamera(); } catch (Exception ex) { errors.Add(FriendlyError(ex)); }
        try { await ReadMicrophone(); } catch (Exception ex) { errors.Add(FriendlyError(ex)); }
        if (errors.Count != 0) throw new InvalidOperationException(string.Join(" ", errors));
    }

    private async Task ReadCamera()
    {
        updating = true;
        try
        {
            BlurToggle.IsEnabled = false;
            SoftwareZoom.IsEnabled = false;
            ResetSoftwareZoom.IsEnabled = false;
            currentCrop = null;
            SoftwareZoom.Value = 1;
            SoftwareZoomDescription.Text = "Driver extension required. This prototype is not yet enabled for your camera's feed in other apps.";
            BlurToggle.IsChecked = false;
            ResetButton.IsEnabled = false;
            ResetButton.Visibility = Visibility.Collapsed;
            FramingControls.Visibility = Visibility.Collapsed;
            PreviewButton.IsEnabled = Cameras.SelectedItem != null;
            foreach (var slider in new[] { Zoom, Pan, Tilt }) slider.IsEnabled = false;
            BlurDescription.Text = Cameras.SelectedItem == null ? "No connected camera found." : "Checking camera driver…";
            if (Cameras.SelectedItem is not DeviceChoice device) return;
            var state = await camera.ReadAsync(device.Id);
            currentCrop = state.SoftwareCrop;
            SoftwareZoom.IsEnabled = currentCrop != null;
            ResetSoftwareZoom.IsEnabled = currentCrop != null;
            SoftwareZoom.Value = currentCrop?.Zoom ?? 1;
            if (currentCrop != null) SoftwareZoomDescription.Text = $"{currentCrop.Zoom:0.0}× · drag the live preview to reposition. Processed by the CameraDock camera extension.";
            BlurToggle.IsEnabled = state.Blur.Supported;
            BlurToggle.IsChecked = state.Blur.Enabled;
            BlurDescription.Text = state.Blur.Supported
                ? "Applied by your camera driver and saved as a Windows default. Other apps may override it."
                : "This driver does not expose background blur. Camera settings may offer additional manufacturer effects.";
            Configure(Zoom, state.Zoom); Configure(Pan, state.Pan); Configure(Tilt, state.Tilt);
            ResetButton.IsEnabled = state.Zoom.Supported || state.Pan.Supported || state.Tilt.Supported;
            ResetButton.Visibility = ResetButton.IsEnabled ? Visibility.Visible : Visibility.Collapsed;
            FramingControls.Visibility = ResetButton.Visibility;
            FramingDescription.Text = ResetButton.IsEnabled ? "Adjust the camera's own framing controls." : "This camera does not expose hardware zoom, pan, or tilt.";
        }
        catch
        {
            BlurDescription.Text = "Camera controls could not be read. Try refreshing or open Camera settings.";
            FramingDescription.Text = "Framing controls are currently unavailable.";
            throw;
        }
        finally { updating = false; }
    }

    private static void Configure(Slider slider, ControlRange range)
    {
        slider.IsEnabled = range.Supported;
        slider.Minimum = range.Minimum;
        slider.Maximum = Math.Max(range.Maximum, range.Minimum);
        slider.TickFrequency = range.Step > 0 ? range.Step : 1;
        slider.SmallChange = slider.TickFrequency;
        slider.LargeChange = slider.TickFrequency * 5;
        slider.Value = range.Current;
        slider.ToolTip = range.Supported ? $"{range.Current:0.##} (range {range.Minimum:0.##}–{range.Maximum:0.##})" : "Not supported by this camera";
    }

    private async Task ReadMicrophone()
    {
        EffectsDescription.Text = "";
        MicrophoneDescription.Text = Microphones.SelectedItem == null ? "No connected microphone found." : "Inspecting driver effects…";
        if (Microphones.SelectedItem is not DeviceChoice device) return;
        try
        {
            var state = await microphone.ReadAsync(device.Id);
            MicrophoneDescription.Text = state.Description;
            EffectsDescription.Text = state.Effects.Length > 0 ? "Reported effects: " + string.Join(", ", state.Effects) : "The driver did not report audio effects through Windows.";
        }
        catch { MicrophoneDescription.Text = "Driver effects could not be read. Open sound settings to inspect this microphone."; throw; }
    }

    private async void CameraChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating) return;
        sliderDelay.Stop();
        cropDelay.Stop();
        await Run(async () =>
        {
            await StopPreview();
            preferences.CameraId = (Cameras.SelectedItem as DeviceChoice)?.Id;
            preferences.Save();
            await ReadCamera();
        });
    }
    private async void MicrophoneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating) return;
        await Run(async () => { preferences.MicrophoneId = (Microphones.SelectedItem as DeviceChoice)?.Id; preferences.Save(); await ReadMicrophone(); });
    }
    private async void BlurClicked(object sender, RoutedEventArgs e)
    {
        if (Cameras.SelectedItem is not DeviceChoice device) return;
        bool enabled = BlurToggle.IsChecked == true;
        await Run(async () =>
        {
            try { await camera.SetBlurAsync(device.Id, enabled); }
            finally { await ReadCamera(); }
        }, "Blur default saved. Apps can override this setting.");
    }
    private void FramingChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating || busy) return;
        pendingControl = (string)((Slider)sender).Tag;
        pendingValue = e.NewValue;
        sliderDelay.Stop(); sliderDelay.Start();
    }
    private async void ResetClicked(object sender, RoutedEventArgs e)
    {
        if (Cameras.SelectedItem is DeviceChoice device)
            await Run(async () => { await camera.ResetFramingAsync(device.Id); await ReadCamera(); }, "Framing reset to driver defaults.");
    }
    private async void PreviewClicked(object sender, RoutedEventArgs e)
    {
        if (previewOpen) { await Run(StopPreview, "Preview closed · camera released"); return; }
        if (Cameras.SelectedItem is not DeviceChoice device) return;
        await Run(async () =>
        {
            previewOpen = true;
            PreviewPanel.Visibility = Visibility.Visible;
            PreviewLabel.Visibility = Visibility.Visible;
            try { await camera.StartPreviewAsync(device.Id); PreviewButton.Content = "Close preview"; }
            catch { await StopPreview(); throw; }
        }, "Preview active · close it to release the camera");
    }
    private async Task StopPreview()
    {
        previewOpen = false;
        try { await camera.StopPreviewAsync(); }
        finally { PreviewImage.Source = null; PreviewPanel.Visibility = Visibility.Collapsed; PreviewButton.Content = "Open preview"; }
    }
    public async Task HidePanel()
    {
        sliderDelay.Stop();
        cropDelay.Stop();
        Hide();
        try { await StopPreview(); } catch (Exception ex) { Status.Text = FriendlyError(ex); }
    }
    private async void WindowDeactivated(object? sender, EventArgs e) { if (IsVisible) await HidePanel(); }
    private async void HideClicked(object sender, RoutedEventArgs e) => await HidePanel();
    private async void WindowKeyDown(object sender, System.Windows.Input.KeyEventArgs e) { if (e.Key == Key.Escape) await HidePanel(); }
    private void HeaderDrag(object sender, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    private async void RefreshClicked(object sender, RoutedEventArgs e) => await Run(RefreshDevices);
    private async void CameraSettingsClicked(object sender, RoutedEventArgs e)
    {
        await HidePanel();
        try { Preferences.OpenSettings("ms-settings:camera"); } catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "CameraDock"); }
    }
    private async void SoundSettingsClicked(object sender, RoutedEventArgs e)
    {
        await HidePanel();
        try { Preferences.OpenSettings("ms-settings:sound"); } catch (Exception ex) { System.Windows.MessageBox.Show(ex.Message, "CameraDock"); }
    }
    private void StartupClicked(object sender, RoutedEventArgs e)
    {
        try { Preferences.LaunchAtSignIn = StartupToggle.IsChecked == true; Status.Text = "Sign-in preference updated."; }
        catch (Exception ex) { StartupToggle.IsChecked = Preferences.LaunchAtSignIn; Status.Text = ex.Message; }
    }
    private async void QuitClicked(object sender, RoutedEventArgs e) => await ((App)System.Windows.Application.Current).Quit();
    public void CloseForExit() { allowClose = true; Close(); }

    private void SoftwareZoomChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updating || busy || currentCrop == null) return;
        currentCrop = currentCrop with { Zoom = (float)e.NewValue };
        SoftwareZoomDescription.Text = $"{currentCrop.Zoom:0.0}× · pending camera update";
        cropDelay.Stop(); cropDelay.Start();
    }
    private async Task ApplyCrop()
    {
        cropDelay.Stop();
        if (currentCrop == null || Cameras.SelectedItem is not DeviceChoice device) return;
        var crop = currentCrop;
        await Run(async () =>
        {
            try
            {
                await camera.SetSoftwareCropAsync(device.Id, crop);
                preferences.Crops[device.Id] = crop;
                preferences.Save();
            }
            finally { await ReadCamera(); }
        }, "Software crop saved as a Windows camera default.");
    }
    private async void ResetSoftwareZoomClicked(object sender, RoutedEventArgs e)
    {
        if (currentCrop == null) return;
        currentCrop = new SoftwareCrop();
        await ApplyCrop();
    }
    private void CropDragStart(object sender, MouseButtonEventArgs e)
    {
        if (currentCrop == null || currentCrop.Zoom <= 1 || busy) return;
        cropDelay.Stop();
        cropDrag = e.GetPosition(PreviewImage); PreviewImage.CaptureMouse();
    }
    private void CropDragMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (cropDrag is not Point previous || currentCrop == null || e.LeftButton != MouseButtonState.Pressed) return;
        var position = e.GetPosition(PreviewImage);
        var image = PreviewImage.Source;
        if (image == null) return;
        double scale = Math.Min(PreviewImage.ActualWidth / image.Width, PreviewImage.ActualHeight / image.Height);
        double horizontal = image.Width * scale * (currentCrop.Zoom - 1);
        double vertical = image.Height * scale * (currentCrop.Zoom - 1);
        if (horizontal <= 0 || vertical <= 0) return;
        currentCrop = currentCrop with
        {
            X = Math.Clamp(currentCrop.X - (float)((position.X - previous.X) / horizontal), 0, 1),
            Y = Math.Clamp(currentCrop.Y - (float)((position.Y - previous.Y) / vertical), 0, 1)
        };
        cropDrag = position;
    }
    private async void CropDragEnd(object sender, MouseButtonEventArgs e)
    {
        if (cropDrag == null) return;
        cropDrag = null; PreviewImage.ReleaseMouseCapture(); await ApplyCrop();
    }
}
