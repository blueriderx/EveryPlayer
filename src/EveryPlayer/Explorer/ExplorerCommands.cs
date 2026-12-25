using System.Runtime.InteropServices;
using EveryPlayer.Core;

namespace EveryPlayer.Explorer;

/// <summary>
/// The receiving end of the Explorer entries. With a plain command line Explorer starts one process per
/// selected file; through these COM objects (registered by <see cref="ShellRegistration"/>) the running player
/// gets the whole selection in a single call, however many files there are. When the player is not running,
/// Windows starts it with "-Embedding" and delivers the call once it is up.
/// </summary>
internal sealed class ExplorerCommands : IDisposable
{
    public const string EmbeddingSwitch = "-Embedding";

    // Written to the registry of every PC the player is registered on: never change them.
    public static readonly Guid Play = new("6E0B1C52-7B1D-4C56-9C0E-3F1B0C7A5D11");
    public static readonly Guid PlayNext = new("6E0B1C52-7B1D-4C56-9C0E-3F1B0C7A5D12");
    public static readonly Guid Add = new("6E0B1C52-7B1D-4C56-9C0E-3F1B0C7A5D13");

    private readonly List<uint> _cookies = [];

    /// <summary>Call on the UI thread; <paramref name="onFiles"/> runs there too, inside Explorer's call, so it must return quickly.</summary>
    public ExplorerCommands(Action<IReadOnlyList<string>, AddMode> onFiles)
    {
        foreach (var (id, mode) in new[] { (Play, AddMode.Play), (PlayNext, AddMode.Next), (Add, AddMode.Append) })
        {
            const uint localServer = 4;
            const uint multipleUse = 1;
            var clsid = id;
            Marshal.ThrowExceptionForHR(CoRegisterClassObject(
                ref clsid, new Factory(() => new Command(paths => onFiles(paths, mode))), localServer, multipleUse, out var cookie));
            _cookies.Add(cookie);
        }
    }

    public void Dispose()
    {
        foreach (var cookie in _cookies)
        {
            _ = CoRevokeClassObject(cookie);
        }

        _cookies.Clear();
    }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject(
        ref Guid clsid, [MarshalAs(UnmanagedType.IUnknown)] object factory, uint context, uint flags, out uint cookie);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint cookie);

    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Factory(Func<object> create) : IClassFactory
    {
        public int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr result)
        {
            result = IntPtr.Zero;
            if (outer != IntPtr.Zero)
            {
                const int noAggregation = unchecked((int)0x80040110);
                return noAggregation;
            }

            var unknown = Marshal.GetIUnknownForObject(create());
            try
            {
                return Marshal.QueryInterface(unknown, in iid, out result);
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }

        public int LockServer(bool locked) => 0;
    }

    /// <summary>One right-click: Explorer sets the selection, then executes.</summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Command(Action<IReadOnlyList<string>> onFiles) : IExecuteCommand, IObjectWithSelection
    {
        private IShellItemArray? _selection;

        public int SetKeyState(uint state) => 0;

        public int SetParameters(string? parameters) => 0;

        public int SetPosition(long point) => 0;

        public int SetShowWindow(int show) => 0;

        public int SetNoShowUI(bool noShowUI) => 0;

        public int SetDirectory(string? directory) => 0;

        public int Execute()
        {
            try
            {
                var paths = Paths(_selection);

                // Explorer puts the clicked file first and the rest behind it; bring an album back in order.
                paths.Sort(NaturalComparer.Instance);
                if (paths.Count > 0)
                {
                    onFiles(paths);
                }
            }
            catch (Exception e)
            {
                Log.Error("explorer command", e);
            }
            finally
            {
                _selection = null;
            }

            return 0;
        }

        public int SetSelection(IShellItemArray? items)
        {
            _selection = items;
            return 0;
        }

        public int GetSelection(ref Guid iid, out IntPtr result)
        {
            const int notImplemented = unchecked((int)0x80004001);
            result = IntPtr.Zero;
            return notImplemented;
        }

        private static List<string> Paths(IShellItemArray? items)
        {
            const uint fileSystemPath = 0x80058000;
            var paths = new List<string>();
            if (items is null || items.GetCount(out var count) < 0)
            {
                return paths;
            }

            for (uint i = 0; i < count; i++)
            {
                if (items.GetItemAt(i, out var item) >= 0
                    && item is not null
                    && item.GetDisplayName(fileSystemPath, out var path) >= 0
                    && !string.IsNullOrEmpty(path))
                {
                    paths.Add(path);
                }
            }

            return paths;
        }
    }
}

[ComImport, ComVisible(true), Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IClassFactory
{
    [PreserveSig]
    int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr result);

    [PreserveSig]
    int LockServer([MarshalAs(UnmanagedType.Bool)] bool locked);
}

[ComImport, ComVisible(true), Guid("7F9185B0-CB92-43C5-80A9-92277A4F7B54"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IExecuteCommand
{
    [PreserveSig]
    int SetKeyState(uint state);

    [PreserveSig]
    int SetParameters([MarshalAs(UnmanagedType.LPWStr)] string? parameters);

    /// <summary>A POINT passed by value: eight bytes, like a long.</summary>
    [PreserveSig]
    int SetPosition(long point);

    [PreserveSig]
    int SetShowWindow(int show);

    [PreserveSig]
    int SetNoShowUI([MarshalAs(UnmanagedType.Bool)] bool noShowUI);

    [PreserveSig]
    int SetDirectory([MarshalAs(UnmanagedType.LPWStr)] string? directory);

    [PreserveSig]
    int Execute();
}

[ComImport, ComVisible(true), Guid("1C9CD5BB-98E9-4491-A60F-31AACC72B83C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IObjectWithSelection
{
    [PreserveSig]
    int SetSelection(IShellItemArray? items);

    [PreserveSig]
    int GetSelection(ref Guid iid, out IntPtr result);
}

/// <summary>Only the two methods used here have real signatures; the others just keep the order.</summary>
[ComImport, Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItemArray
{
    void BindToHandler();

    void GetPropertyStore();

    void GetPropertyDescriptionList();

    void GetAttributes();

    [PreserveSig]
    int GetCount(out uint count);

    [PreserveSig]
    int GetItemAt(uint index, out IShellItem? item);

    void EnumItems();
}

[ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IShellItem
{
    void BindToHandler();

    void GetParent();

    [PreserveSig]
    int GetDisplayName(uint form, [MarshalAs(UnmanagedType.LPWStr)] out string? name);

    void GetAttributes();

    void Compare();
}
