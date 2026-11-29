using System.Buffers.Binary;
using CameraDock;

int passed = 0;
void Check(string name, Action action)
{
    action();
    Console.WriteLine("PASS " + name);
    passed++;
}
void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"Expected {expected}, got {actual}");
}
void Throws<T>(Action action) where T : Exception
{
    try { action(); } catch (T) { return; }
    throw new Exception("Expected " + typeof(T).Name);
}

Check("Camera failures retain their failing operation, original HRESULT, and exception", () =>
{
    var original = new System.Runtime.InteropServices.COMException("Invalid pointer", unchecked((int)0x80004003));
    try
    {
        CameraOperation.Run<int>("Read software zoom", () => throw original);
        throw new Exception("Expected camera failure");
    }
    catch (System.Runtime.InteropServices.COMException error)
    {
        Equal(true, ReferenceEquals(original, error));
        Equal(unchecked((int)0x80004003), error.HResult);
        Equal("Read software zoom", CameraOperation.FailedAt(error));
        CameraOperation.RecordFailure(error, "Read camera");
        Equal("Read software zoom", CameraOperation.FailedAt(error));
    }
});

Check("Clamp hardware ranges and snap steps relative to minimum", () =>
{
    var range = new ControlRange(true, 3, 23, 5);
    Equal(3d, range.Normalize(-10)); Equal(23d, range.Normalize(100));
    Equal(8d, range.Normalize(9)); Equal(13d, range.Normalize(10.5));
});
Check("Negative pan values and absent step sizes", () =>
{
    Equal(-15d, new ControlRange(true, -90, 90, 5).Normalize(-13));
    Equal(2d, new ControlRange(true, 0, 10, 0).Normalize(2.4));
});
Check("Unsupported and invalid input cannot become device writes", () =>
{
    Throws<ArgumentOutOfRangeException>(() => new ControlRange(false).Normalize(1));
    Throws<ArgumentOutOfRangeException>(() => new ControlRange(true).Normalize(double.NaN));
    Throws<ArgumentOutOfRangeException>(() => new ControlRange(true).Normalize(double.PositiveInfinity));
});
Check("KS request matches Windows GUID and little endian wire layout", () =>
{
    byte[] property = CameraProperty.Request(CameraProperty.ExtendedSet, 41, 2);
    Equal(24, property.Length); Equal(CameraProperty.ExtendedSet, new Guid(property.AsSpan(0, 16)));
    Equal(41u, BinaryPrimitives.ReadUInt32LittleEndian(property.AsSpan(16)));
    Equal(2u, BinaryPrimitives.ReadUInt32LittleEndian(property.AsSpan(20)));
});
Check("Blur payload is filter scoped, versioned, and contains no fabricated capabilities", () =>
{
    var bytes = CameraProperty.BlurPayload(1);
    Equal(40, bytes.Length); Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(bytes));
    Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)));
    Equal(40u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8)));
    Equal(1UL, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(16)));
    Equal(0UL, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(24)));
});
Check("Capability and current state are independent", () =>
{
    var bytes = CameraProperty.BlurPayload(0);
    BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24), 7);
    var state = CameraProperty.ReadBlur(bytes);
    Equal(true, state.Supported); Equal(false, state.Enabled);
    bytes[16] = 5;
    Equal(true, CameraProperty.ReadBlur(bytes).Enabled);
    bytes[24] = 2;
    Equal(false, CameraProperty.ReadBlur(bytes).Supported);
});
Check("Malformed driver responses are rejected", () =>
{
    Throws<InvalidDataException>(() => CameraProperty.ReadBlur(new byte[12]));
    var bytes = CameraProperty.BlurPayload(1);
    bytes[0] = 2;
    Throws<InvalidDataException>(() => CameraProperty.ReadBlur(bytes));
    bytes[0] = 1; bytes[8] = 80;
    Throws<InvalidDataException>(() => CameraProperty.ReadBlur(bytes));
});
Check("Software crop wire contract and boundaries", () =>
{
    var crop = new SoftwareCrop(4, 0, 1);
    byte[] data = crop.ToBytes();
    Equal(24, data.Length);
    Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(data));
    Equal(24u, BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)));
    Equal(4f, BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(8)));
    Equal(crop, SoftwareCrop.FromBytes(data));
    Throws<ArgumentOutOfRangeException>(() => new SoftwareCrop(float.NaN).ToBytes());
    Throws<ArgumentOutOfRangeException>(() => new SoftwareCrop(.9f).ToBytes());
    Throws<ArgumentOutOfRangeException>(() => new SoftwareCrop(2, -1).ToBytes());
    Throws<InvalidDataException>(() => SoftwareCrop.FromBytes(new byte[24]));
    data[20] = 1;
    Throws<InvalidDataException>(() => SoftwareCrop.FromBytes(data));
});
Console.WriteLine($"{passed} checks passed.");
