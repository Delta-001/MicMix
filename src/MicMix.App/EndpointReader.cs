using System.Runtime.InteropServices;

namespace MicMix;

// NAudio's PropertyStore walks every property of an endpoint for each lookup: about 2.5 s of CPU
// per inventory with 23 endpoints. IPropertyStore::GetValue reads the two needed keys directly.
internal static class EndpointReader
{
    private const int DeviceStateActive = 1, StorageRead = 0;
    private const ushort VtLpwstr = 31, VtBlob = 65;
    private static readonly Guid EnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static PropertyKey friendlyName = new(new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), 14);
    private static PropertyKey deviceFormat = new(new("F19F064D-082C-4E27-BC73-6882A1BB8E4C"), 0);

    /// <summary>Active endpoints of one direction (0 = render, 1 = capture), without opening any audio client.</summary>
    public static List<(string Id, string Name, byte[]? Format)> Read(int flow)
    {
        var result = new List<(string, string, byte[]?)>();
        // Late-bound creation: NAudio may already own the runtime wrapper of this COM object.
        var enumerator = (IEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(EnumeratorClass, true)!)!;
        ICollection? collection = null;
        try
        {
            Marshal.ThrowExceptionForHR(enumerator.EnumAudioEndpoints(flow, DeviceStateActive, out collection));
            Marshal.ThrowExceptionForHR(collection.GetCount(out int count));
            for (int i = 0; i < count; i++)
            {
                IDevice? device = null;
                IPropertyStore? store = null;
                try
                {
                    Marshal.ThrowExceptionForHR(collection.Item(i, out device));
                    Marshal.ThrowExceptionForHR(device.GetId(out string id));
                    Marshal.ThrowExceptionForHR(device.OpenPropertyStore(StorageRead, out store));
                    result.Add((id, Text(store, ref friendlyName) ?? "Périphérique sans nom", Blob(store, ref deviceFormat)));
                }
                catch (Exception ex) { Log.Write("Endpoint ignoré : " + ex.Message); }
                finally { Release(store); Release(device); }
            }
        }
        finally { Release(collection); Release(enumerator); }
        return result;
    }
    private static string? Text(IPropertyStore store, ref PropertyKey key)
    {
        Marshal.ThrowExceptionForHR(store.GetValue(ref key, out var value));
        try { return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.First) : null; }
        finally { PropVariantClear(ref value); }
    }
    private static byte[]? Blob(IPropertyStore store, ref PropertyKey key)
    {
        Marshal.ThrowExceptionForHR(store.GetValue(ref key, out var value));
        try
        {
            int size = (int)(value.First.ToInt64() & 0x7FFFFFFF); // BLOB { ULONG cbSize; BYTE* pBlobData; }
            if (value.Type != VtBlob || size <= 0 || value.Second == IntPtr.Zero) return null;
            var bytes = new byte[size];
            Marshal.Copy(value.Second, bytes, 0, size);
            return bytes;
        }
        finally { PropVariantClear(ref value); }
    }
    private static void Release(object? com) { if (com != null) Marshal.ReleaseComObject(com); }

    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropVariant value);
    [StructLayout(LayoutKind.Sequential)] private struct PropertyKey(Guid format, int id) { public Guid Format = format; public int Id = id; }
    [StructLayout(LayoutKind.Sequential)] private struct PropVariant { public ushort Type, Reserved1, Reserved2, Reserved3; public IntPtr First, Second; }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out ICollection devices);
    }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICollection
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(int index, out IDevice device);
    }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, out IntPtr result);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    }
    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetAt(int index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }
}
