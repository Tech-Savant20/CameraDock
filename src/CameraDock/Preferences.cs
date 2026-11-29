using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace CameraDock;

public sealed class Preferences
{
    private static readonly string DefaultPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CameraDock", "preferences.json");
    private readonly string filePath;
    public Preferences() : this(DefaultPath) { }
    public Preferences(string filePath) { this.filePath = filePath; }
    public string? CameraId { get; set; }
    public string? MicrophoneId { get; set; }
    public Dictionary<string, SoftwareCrop> Crops { get; set; } = new();
    public static Preferences Load()
    {
        try { return JsonSerializer.Deserialize<Preferences>(File.ReadAllText(DefaultPath)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
        string temporary = filePath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this));
        File.Move(temporary, filePath, true);
    }
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static bool LaunchAtSignIn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("CameraDock") is string value && value == StartupCommand;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("CameraDock", StartupCommand);
            else key.DeleteValue("CameraDock", false);
        }
    }
    private static string StartupCommand => $"\"{Environment.ProcessPath}\" --background";
    public static void OpenSettings(string page) => Process.Start(new ProcessStartInfo(page) { UseShellExecute = true });
}
