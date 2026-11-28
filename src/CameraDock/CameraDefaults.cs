using System.Runtime.InteropServices;

namespace CameraDock;

// The small native surface used here mirrors mfidl.h (Windows SDK 26100).
// Explicit vtable calls keep IMFAttributes' PROPVARIANT-heavy ABI out of the UI.
internal static unsafe class CameraDefaults
{
    private static readonly Guid ManagerClass = new("6C92B540-5854-4A17-92B6-AC89C96E9683");
    private static readonly Guid ManagerInterface = new("A624F617-4704-4206-8A6D-EBDA4A093985");
    private static readonly Guid SymbolicLink = new("58F0AAD8-22BF-4F8A-BB3D-D2C4978C6E2F");

    private static T WithDefaults<T>(string deviceId, Func<nint, nint, T> action)
    {
        Check(MFStartup(0x20070, 0));
        nint attributes = 0, manager = 0, collection = 0;
        try
        {
            Check(MFCreateAttributes(out attributes, 1));
            var key = SymbolicLink;
            fixed (char* value = deviceId)
                Check(((delegate* unmanaged[Stdcall]<nint, Guid*, char*, int>)Slot(attributes, 25))(attributes, &key, value));
            var cls = ManagerClass;
            var iid = ManagerInterface;
            Check(CoCreateInstance(&cls, 0, 1, &iid, out manager));
            Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(manager, 3))(manager, attributes, &collection));
            return action(manager, collection);
        }
        finally
        {
            Release(collection);
            if (manager != 0) ((delegate* unmanaged[Stdcall]<nint, void>)Slot(manager, 5))(manager);
            Release(manager);
            Release(attributes);
            MFShutdown();
        }
    }

    public static ulong? ReadBlurFlags(string deviceId) => WithDefaults<ulong?>(deviceId, (_, collection) =>
    {
        uint count = ((delegate* unmanaged[Stdcall]<nint, uint>)Slot(collection, 33))(collection);
        for (uint i = 0; i < count; i++)
        {
            nint defaults = 0;
            try
            {
                Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(collection, 34))(collection, i, &defaults));
                nint control = 0, data = 0;
                uint controlSize = 0, dataSize = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, nint*, uint*, nint*, uint*, int>)Slot(defaults, 5))(
                    defaults, &control, &controlSize, &data, &dataSize));
                try
                {
                    if (controlSize < 24 || control == 0) continue;
                    if (*(Guid*)control == CameraProperty.ExtendedSet && *(uint*)(control + 16) == CameraProperty.BackgroundSegmentation)
                    {
                        if (dataSize < 32 || data == 0) throw new InvalidDataException("The stored blur default is incomplete.");
                        return *(ulong*)(data + 16);
                    }
                }
                finally { Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(defaults, 6))(defaults)); }
            }
            finally { Release(defaults); }
        }
        return null;
    });

    public static void SaveBlur(string deviceId, ulong flags)
    {
        WithDefaults(deviceId, (manager, collection) =>
        {
            nint defaults = 0;
            try
            {
            // IMFAttributes has 30 methods after IUnknown. Extended defaults are slot 35.
            Check(((delegate* unmanaged[Stdcall]<nint, int, uint, uint, uint, nint*, int>)Slot(collection, 35))(
                collection, 1, CameraProperty.BackgroundSegmentation, uint.MaxValue, 40, &defaults));
            nint control = 0, data = 0;
            uint controlSize = 0, dataSize = 0;
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, uint*, nint*, uint*, int>)Slot(defaults, 5))(
                defaults, &control, &controlSize, &data, &dataSize));
            try
            {
                if (controlSize < 24 || dataSize < 40 || control == 0 || data == 0)
                    throw new InvalidDataException("Windows returned an incomplete camera default buffer.");
                var property = CameraProperty.Request(CameraProperty.ExtendedSet, CameraProperty.BackgroundSegmentation, 2);
                Marshal.Copy(property, 0, control, property.Length);
                var payload = CameraProperty.BlurPayload(flags);
                Marshal.Copy(payload, 0, data, payload.Length);
            }
            finally { Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(defaults, 6))(defaults)); }
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(manager, 4))(manager, collection));
                return true;
            }
            finally { Release(defaults); }
        });
        if (ReadBlurFlags(deviceId) != flags) throw new InvalidOperationException("Windows did not retain the requested blur default.");
    }

    private static nint Slot(nint instance, int index) => (*(nint**)instance)[index];
    private static void Release(nint instance) { if (instance != 0) Marshal.Release(instance); }
    private static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFShutdown();
    [DllImport("mfplat.dll", ExactSpelling = true)] private static extern int MFCreateAttributes(out nint attributes, uint size);
    [DllImport("ole32.dll", ExactSpelling = true)] private static extern int CoCreateInstance(Guid* clsid, nint outer, uint context, Guid* iid, out nint result);
}
