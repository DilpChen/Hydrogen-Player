using System.Runtime.InteropServices;

namespace HydrogenPlayer.Helpers;

/// <summary>
/// Win32 common item dialogs. Unlike the WinRT pickers, these also work when
/// Hydrogen Player runs elevated on Windows.
/// </summary>
internal static class FileDialogService
{
    private const uint FosNoChangeDir = 0x00000008;
    private const uint FosPickFolders = 0x00000020;
    private const uint FosForceFileSystem = 0x00000040;
    private const uint FosAllowMultiSelect = 0x00000200;
    private const uint FosPathMustExist = 0x00000800;
    private const uint FosFileMustExist = 0x00001000;
    private const uint SigdnFileSystemPath = 0x80058000;
    private const int ErrorCancelled = unchecked((int)0x800704C7);
    private const int EAbort = unchecked((int)0x80004004);

    public static string? PickFile(
        IntPtr owner,
        string title,
        string filterName,
        string filterPattern)
    {
        var paths = PickFiles(owner, title, filterName, filterPattern, allowMultiple: false);
        return paths.Length == 0 ? null : paths[0];
    }

    public static string[] PickFiles(
        IntPtr owner,
        string title,
        string filterName,
        string filterPattern,
        bool allowMultiple)
    {
        var dialog = CreateDialog();
        try
        {
            dialog.SetTitle(title);
            dialog.SetFileTypes(1, new[]
            {
                new FilterSpec { Name = filterName, Pattern = filterPattern }
            });
            dialog.GetOptions(out var options);
            var flags = options | FosForceFileSystem | FosFileMustExist | FosPathMustExist | FosNoChangeDir;
            if (allowMultiple)
            {
                flags |= FosAllowMultiSelect;
            }

            dialog.SetOptions(flags);
            var result = dialog.Show(owner);
            if (IsCancelled(result))
            {
                return Array.Empty<string>();
            }

            Marshal.ThrowExceptionForHR(result);
            if (!allowMultiple)
            {
                dialog.GetResult(out var item);
                try
                {
                    return new[] { GetFileSystemPath(item) };
                }
                finally
                {
                    _ = Marshal.FinalReleaseComObject(item);
                }
            }

            dialog.GetResults(out var items);
            try
            {
                Marshal.ThrowExceptionForHR(items.GetCount(out var count));
                var paths = new string[count];
                for (uint index = 0; index < count; index++)
                {
                    Marshal.ThrowExceptionForHR(items.GetItemAt(index, out var item));
                    try
                    {
                        paths[index] = GetFileSystemPath(item);
                    }
                    finally
                    {
                        _ = Marshal.FinalReleaseComObject(item);
                    }
                }

                return paths;
            }
            finally
            {
                _ = Marshal.FinalReleaseComObject(items);
            }
        }
        finally
        {
            _ = Marshal.FinalReleaseComObject(dialog);
        }
    }

    public static string? PickFolder(IntPtr owner, string title)
    {
        var dialog = CreateDialog();
        try
        {
            dialog.SetTitle(title);
            dialog.GetOptions(out var options);
            dialog.SetOptions(options | FosPickFolders | FosForceFileSystem | FosPathMustExist | FosNoChangeDir);

            var result = dialog.Show(owner);
            if (IsCancelled(result))
            {
                return null;
            }

            Marshal.ThrowExceptionForHR(result);
            dialog.GetResult(out var item);
            try
            {
                return GetFileSystemPath(item);
            }
            finally
            {
                _ = Marshal.FinalReleaseComObject(item);
            }
        }
        finally
        {
            _ = Marshal.FinalReleaseComObject(dialog);
        }
    }

    private static IFileOpenDialog CreateDialog()
    {
        return (IFileOpenDialog)new FileOpenDialog();
    }

    private static bool IsCancelled(int result) => result == ErrorCancelled || result == EAbort;

    private static string GetFileSystemPath(IShellItem item)
    {
        Marshal.ThrowExceptionForHR(item.GetDisplayName(SigdnFileSystemPath, out var pathPointer));
        try
        {
            return Marshal.PtrToStringUni(pathPointer)
                ?? throw new InvalidOperationException("The selected item does not have a file-system path.");
        }
        finally
        {
            Marshal.FreeCoTaskMem(pathPointer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FilterSpec
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string Name;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string Pattern;
    }

    [ComImport]
    [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialog
    {
    }

    [ComImport]
    [Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig]
        int Show(IntPtr parent);

        void SetFileTypes(
            uint fileTypeCount,
            [In, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] FilterSpec[] filterSpecs);

        void SetFileTypeIndex(uint fileTypeIndex);

        void GetFileTypeIndex(out uint fileTypeIndex);

        void Advise(IntPtr events, out uint cookie);

        void Unadvise(uint cookie);

        void SetOptions(uint options);

        void GetOptions(out uint options);

        void SetDefaultFolder(IShellItem folder);

        void SetFolder(IShellItem folder);

        void GetFolder(out IShellItem folder);

        void GetCurrentSelection(out IShellItem item);

        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string fileName);

        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string fileName);

        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);

        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);

        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);

        void GetResult(out IShellItem item);

        void AddPlace(IShellItem item, int placement);

        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);

        void Close([MarshalAs(UnmanagedType.Error)] int result);

        void SetClientGuid(ref Guid guid);

        void ClearClientData();

        void SetFilter(IntPtr filter);

        void GetResults(out IShellItemArray items);

        void GetSelectedItems(out IShellItemArray items);
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig]
        int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid interfaceId, out IntPtr result);

        [PreserveSig]
        int GetParent(out IShellItem parent);

        [PreserveSig]
        int GetDisplayName(uint nameType, out IntPtr name);

        [PreserveSig]
        int GetAttributes(uint mask, out uint attributes);

        [PreserveSig]
        int Compare(IShellItem item, uint hint, out int order);
    }

    [ComImport]
    [Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig]
        int BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid interfaceId, out IntPtr result);

        [PreserveSig]
        int GetPropertyStore(uint flags, ref Guid interfaceId, out IntPtr store);

        [PreserveSig]
        int GetPropertyDescriptionList(IntPtr propertyKey, ref Guid interfaceId, out IntPtr list);

        [PreserveSig]
        int GetAttributes(uint flags, uint mask, out uint attributes);

        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int GetItemAt(uint index, out IShellItem item);

        [PreserveSig]
        int EnumItems(out IntPtr enumerator);
    }
}
