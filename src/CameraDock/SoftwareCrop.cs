using System.Buffers.Binary;

namespace CameraDock;

// Wire contract shared with native/Crop.h. Controls are sent through Windows'
// device-scoped KS interface, not an unauthenticated global pipe or shared file.
public record SoftwareCrop(float Zoom = 1, float X = .5f, float Y = .5f)
{
    public static readonly Guid PropertySet = new("92938CF4-30E6-4CF3-AAAE-7260D7505BE4");
    public void Validate()
    {
        if (!float.IsFinite(Zoom) || Zoom < 1 || Zoom > 4 || !float.IsFinite(X) || X < 0 || X > 1 || !float.IsFinite(Y) || Y < 0 || Y > 1)
            throw new ArgumentOutOfRangeException(nameof(Zoom), "Crop settings require zoom 1–4 and positions 0–1.");
    }
    public byte[] ToBytes()
    {
        Validate();
        byte[] data = new byte[24];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 24);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(8), Zoom);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(12), X);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(16), Y);
        return data;
    }
    public static SoftwareCrop FromBytes(byte[] data)
    {
        if (data.Length != 24 || BinaryPrimitives.ReadUInt32LittleEndian(data) != 1 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4)) != 24 ||
            BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(20)) != 0)
            throw new InvalidDataException("The CameraDock extension returned an incompatible crop payload.");
        var crop = new SoftwareCrop(BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(8)),
            BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(12)), BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(16)));
        crop.Validate();
        return crop;
    }
}
