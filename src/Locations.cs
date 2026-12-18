using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace LanKite
{
    public partial class Desktop
    {
        // Only touched on the WPF dispatcher. The tray and toolbar use the same request.
        sealed class LocationRequest
        {
            public string Path;
            public Button Source;
            public bool Select;
            public LocationRequest Next;
        }

        readonly Dictionary<string, LocationRequest> openingFolders =
            new Dictionary<string, LocationRequest>(StringComparer.OrdinalIgnoreCase);

        void OpenInbox()
        {
            Explore(id.Pref.Folder, false, B("Inbox"));
        }

        void Explore(string path, bool select, Button source)
        {
            if (disposed || !source.IsEnabled) return;
            try
            {
                if (String.IsNullOrWhiteSpace(path)) throw new FileNotFoundException("文件已移动或删除。");
                string folder = select ? Path.GetDirectoryName(path) : path;
                if (String.IsNullOrEmpty(folder)) throw new DirectoryNotFoundException("找不到文件夹。");
                folder = folder.TrimEnd('\\', '/');
                var request = new LocationRequest { Path = path, Source = source, Select = select };
                LocationRequest active;
                if (openingFolders.TryGetValue(folder, out active))
                {
                    // A second file in the same folder should win, without racing two windows.
                    if (select && !String.Equals(active.Path, path, StringComparison.OrdinalIgnoreCase))
                        active.Next = request;
                    return;
                }
                ShowLocation(folder, request);
            }
            catch (Exception ex) { Alert(Explain(ex)); }
        }

        async void ShowLocation(string folder, LocationRequest request)
        {
            openingFolders.Add(folder, request);
            var button = request.Source;
            var label = request.Select ? null : T("InboxLabel");
            var original = button.Content;
            string originalLabel = label == null ? null : label.Text;
            button.IsEnabled = false;
            if (label != null) label.Text = "打开中…";
            else button.Content = "定位中…";
            // This short guard only affects this button, never the next file in the same folder.
            var guard = Task.Delay(400);
            try
            {
                await LocationShell.OpenAsync(request.Path, request.Select);
            }
            catch (Exception ex)
            {
                if (!disposed) Alert(Explain(ex));
            }
            finally
            {
                openingFolders.Remove(folder);
                if (!disposed && request.Next != null) ShowLocation(folder, request.Next);
            }
            await guard;
            if (label != null) label.Text = originalLabel;
            else button.Content = original;
            button.IsEnabled = true;
        }
    }

    internal static class LocationShell
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        static extern void SHParseDisplayName(string path, IntPtr context, out IntPtr pidl, uint attributes, IntPtr result);

        [DllImport("shell32.dll", ExactSpelling = true, PreserveSig = false)]
        static extern void SHOpenFolderAndSelectItems(IntPtr pidl, uint count, IntPtr children, uint flags);

        [DllImport("ole32.dll")] static extern int OleInitialize(IntPtr reserved);
        [DllImport("ole32.dll")] static extern void OleUninitialize();

        internal static Task OpenAsync(string path, bool select)
        {
            // File system checks and shell extensions can block. Explorer needs an initialized STA.
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var worker = new Thread(() =>
            {
                try
                {
                    Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
                    try
                    {
                        if (select) Reveal(path);
                        else OpenFolder(path);
                    }
                    finally { OleUninitialize(); }
                    done.SetResult(true);
                }
                catch (Exception ex) { done.SetException(ex); }
            }) { IsBackground = true, Name = "LanKite Explorer" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            return done.Task;
        }

        static void Reveal(string path)
        {
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new FileNotFoundException("文件已移动或删除。");
            IntPtr pidl;
            SHParseDisplayName(path, IntPtr.Zero, out pidl, 0, IntPtr.Zero);
            // With zero children the shell opens the parent and selects the item, even for folders.
            try { SHOpenFolderAndSelectItems(pidl, 0, IntPtr.Zero, 0); }
            finally { Marshal.FreeCoTaskMem(pidl); }
        }

        static void OpenFolder(string folder)
        {
            Directory.CreateDirectory(folder);
            var type = Type.GetTypeFromProgID("Shell.Application", true);
            object shell = Activator.CreateInstance(type);
            try { type.InvokeMember("Open", BindingFlags.InvokeMethod, null, shell, new object[] { folder }); }
            finally { Marshal.ReleaseComObject(shell); }
        }
    }
}
