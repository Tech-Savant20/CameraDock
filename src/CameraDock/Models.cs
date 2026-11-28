using System.Buffers.Binary;

namespace CameraDock;

public record DeviceChoice(string Id, string Name) { public override string ToString() => Name; }
public record ControlRange(bool Supported, double Minimum = 0, double Maximum = 0,
    double Step = 1, double Default = 0, double Current = 0)
{
    public double Normalize(double value)
    {
        if (!Supported || !double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        double step = Step > 0 ? Step : 1;
        return Math.Clamp(Minimum + Math.Round((value - Minimum) / step, MidpointRounding.AwayFromZero) * step, Minimum, Maximum);
    }
}
public record BlurState(bool Supported, bool Enabled, ulong Flags = 0, ulong Capabilities = 0);
public record CameraState(BlurState Blur, ControlRange Zoom, ControlRange Pan, ControlRange Tilt, SoftwareCrop? SoftwareCrop = null);
public record MicrophoneState(string Description, string[] Effects, bool NoiseSuppressionReported);

// Wire format from ksmedia.h, not a software image effect.
public static class CameraProperty
{
    public static readonly Guid ExtendedSet = new("1CB79112-C0D2-4213-9CA6-CD4FDB927972");
    public static readonly Guid LegacySet = new("C6E13370-30AC-11D0-A18C-00A0C9118956");
    public const uint BackgroundSegmentation = 41;
    public static byte[] Request(Guid set, uint id, uint operation)
    {
        var bytes = new byte[24];
        set.TryWriteBytes(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), id);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), operation);
        return bytes;
    }
    public static BlurState ReadBlur(byte[] data)
    {
        if (data.Length < 32 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 1 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) < 32 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8)) > data.Length)
            throw new InvalidDataException("The camera returned an invalid effect response.");
        ulong flags = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(16));
        ulong caps = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(24));
        return new((caps & 1) != 0, (flags & 1) != 0, flags, caps);
    }
    public static byte[] BlurPayload(ulong flags)
    {
        var bytes = new byte[40]; // KSCAMERA_EXTENDEDPROP_HEADER + VALUE
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), uint.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 40);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), flags);
        return bytes;
    }
}
