// Windows-only. This uses the OLE clipboard of an isolated CI runner.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using OleData = System.Runtime.InteropServices.ComTypes.IDataObject;

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
public sealed class VirtualSource : OleData
{
    [DllImport("shell32.dll")]
    private static extern int SHCreateStdEnumFmtEtc(uint count, [In] FORMATETC[] formats, out IEnumFORMATETC result);
    [DllImport("shlwapi.dll")]
    private static extern IntPtr SHCreateMemStream(byte[] data, uint length);
    [DllImport("ole32.dll")]
    private static extern int StgCreateDocfile(IntPtr name, uint mode, uint reserved, out IStorage storage);
    [ComImport, Guid("0000000B-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IStorage
    {
        void CreateStream([MarshalAs(UnmanagedType.LPWStr)] string name, uint mode, uint reserved1,
            uint reserved2, out IStream stream);
    }

    private static readonly short Group = unchecked((short)DataFormats.GetDataFormat("FileGroupDescriptorW").Id);
    private static readonly short Content = unchecked((short)DataFormats.GetDataFormat("FileContents").Id);
    private readonly string[] names;
    private readonly TYMED medium;
    public int Renders;
    public int LastEffect;
    public VirtualSource(TYMED type, params string[] offered) { names = offered; medium = type; }
    public static byte[] Payload(int index) { return Encoding.UTF8.GetBytes("Ferry transfer payload " + index + " 日本語"); }

    private static FORMATETC Format(short id, int index, TYMED type)
    {
        return new FORMATETC { cfFormat = id, dwAspect = DVASPECT.DVASPECT_CONTENT, tymed = type, lindex = index };
    }

    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)
    {
        if (direction != DATADIR.DATADIR_GET) throw new NotImplementedException();
        var formats = new List<FORMATETC>();
        formats.Add(Format(Group, -1, TYMED.TYMED_HGLOBAL));
        for (int i = 0; i < names.Length; i++) formats.Add(Format(Content, i, medium));
        IEnumFORMATETC result;
        Marshal.ThrowExceptionForHR(SHCreateStdEnumFmtEtc((uint)formats.Count, formats.ToArray(), out result));
        return result;
    }

    public int QueryGetData(ref FORMATETC f)
    {
        if (f.cfFormat == Group && (f.tymed & TYMED.TYMED_HGLOBAL) != 0) return 0;
        if (f.cfFormat == Content && (f.tymed & medium) != 0 && f.lindex >= 0 && f.lindex < names.Length) return 0;
        return unchecked((int)0x80040064);
    }

    public void GetData(ref FORMATETC f, out STGMEDIUM result)
    {
        Marshal.ThrowExceptionForHR(QueryGetData(ref f));
        result = new STGMEDIUM();
        if (f.cfFormat == Group)
        {
            // FILEGROUPDESCRIPTORW contains one DWORD and N FILEDESCRIPTORW entries.
            byte[] buffer = new byte[4 + 592 * names.Length];
            BitConverter.GetBytes(names.Length).CopyTo(buffer, 0);
            for (int i = 0; i < names.Length; i++)
            {
                int offset = 4 + 592 * i;
                BitConverter.GetBytes(4).CopyTo(buffer, offset); // FD_ATTRIBUTES
                BitConverter.GetBytes(0x80).CopyTo(buffer, offset + 36);
                Encoding.Unicode.GetBytes(names[i]).CopyTo(buffer, offset + 72);
            }
            result.tymed = TYMED.TYMED_HGLOBAL;
            result.unionmember = Marshal.AllocHGlobal(buffer.Length);
            Marshal.Copy(buffer, 0, result.unionmember, buffer.Length);
            return;
        }

        Renders++;
        byte[] bytes = Payload(f.lindex);
        result.tymed = medium;
        if (medium == TYMED.TYMED_ISTREAM)
        {
            result.unionmember = SHCreateMemStream(bytes, (uint)bytes.Length);
        }
        else
        {
            // Compound document transport like an MSG, without any private mail.
            IStorage storage;
            Marshal.ThrowExceptionForHR(StgCreateDocfile(IntPtr.Zero, 0x04001012, 0, out storage));
            try
            {
                IStream stream;
                storage.CreateStream("TestStream", 0x1012, 0, 0, out stream);
                try { stream.Write(bytes, bytes.Length, IntPtr.Zero); stream.Commit(0); }
                finally { Marshal.ReleaseComObject(stream); }
                result.unionmember = Marshal.GetComInterfaceForObject(storage, typeof(IStorage));
            }
            finally { Marshal.ReleaseComObject(storage); }
        }
    }

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("kernel32.dll")]
    private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")]
    private static extern bool GlobalUnlock(IntPtr handle);
    public void SetData(ref FORMATETC format, ref STGMEDIUM data, bool release)
    {
        if (format.cfFormat == unchecked((short)DataFormats.GetDataFormat("Performed DropEffect").Id)
            && data.tymed == TYMED.TYMED_HGLOBAL)
        {
            IntPtr value = GlobalLock(data.unionmember);
            if (value != IntPtr.Zero) { LastEffect = Marshal.ReadInt32(value); GlobalUnlock(data.unionmember); }
        }
        if (release) ReleaseStgMedium(ref data);
    }
    public int GetCanonicalFormatEtc(ref FORMATETC input, out FORMATETC output)
    { output = input; output.ptd = IntPtr.Zero; return 0x40130; }
    public void GetDataHere(ref FORMATETC format, ref STGMEDIUM medium) { throw new NotImplementedException(); }
    public int DAdvise(ref FORMATETC format, ADVF flags, IAdviseSink sink, out int cookie)
    { cookie = 0; return unchecked((int)0x80040003); }
    public void DUnadvise(int cookie) { throw new NotImplementedException(); }
    public int EnumDAdvise(out IEnumSTATDATA data) { data = null; return unchecked((int)0x80040003); }
}

internal static class VirtualFileTests
{
    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr reserved);
    [DllImport("ole32.dll")] private static extern void OleUninitialize();
    [DllImport("ole32.dll")] private static extern int OleSetClipboard(OleData source);
    private static Type transfers;
    private static Type helper;
    private static object Call(string name, params object[] args)
    {
        try { return transfers.GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static void Assert(bool ok, string description)
    {
        if (!ok) throw new Exception("FAIL " + description);
        Console.WriteLine("PASS " + description);
    }
    private static void WaitForFile(string path)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.Background, new Action(delegate { }));
            if (File.Exists(path) && new FileInfo(path).Length > 0) return;
            Thread.Sleep(30);
        }
        throw new IOException("No file produced: " + path);
    }

    private static DragEventArgs RaiseDrop(UIElement view, RoutedEvent route, DragDropEffects allowed)
    {
        var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),
            BindingFlags.NonPublic | BindingFlags.Instance, null,
            new object[] { Clipboard.GetDataObject(), DragDropKeyStates.None, allowed, view, new Point(15, 250) }, null);
        args.RoutedEvent = route;
        view.RaiseEvent(args);
        return args;
    }

    private static void TestWindow(Assembly assembly, string root)
    {
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Type windowType = assembly.GetType("Ferry.MainWindow", true);
        var window = (Window)Activator.CreateInstance(windowType, new object[] { null, root });
        try
        {
            window.Show();
            Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            var state = windowType.GetProperty("ActiveState", flags).GetValue(window, null);
            var context = windowType.GetProperty("ActiveContext", flags).GetValue(window, null);
            var mail = new VirtualSource(TYMED.TYMED_ISTREAM, "received.eml");
            Marshal.ThrowExceptionForHR(OleSetClipboard(mail));
            windowType.GetMethod("Paste", flags).Invoke(window, new object[] { state });
            WaitForFile(Path.Combine(root, "received.eml"));
            Assert(mail.Renders > 0, "live tab Paste handler saves a message stream");

            foreach (string field in new string[] { "ListView", "GridView" })
            {
                var view = (UIElement)context.GetType().GetField(field, flags).GetValue(context);
                var source = new VirtualSource(TYMED.TYMED_ISTREAM, field + ".bin");
                Marshal.ThrowExceptionForHR(OleSetClipboard(source));
                var denied = RaiseDrop(view, DragDrop.DropEvent, DragDropEffects.Move);
                Assert(denied.Handled && denied.Effects == DragDropEffects.None && source.Renders == 0,
                    field + " rejects move-only offers");
                var over = RaiseDrop(view, DragDrop.DragOverEvent, DragDropEffects.Copy | DragDropEffects.Move);
                Assert(over.Handled && over.Effects == DragDropEffects.Copy && source.Renders == 0,
                    field + " advertises copy without rendering");
                var dropped = RaiseDrop(view, DragDrop.DropEvent, DragDropEffects.Copy | DragDropEffects.Move);
                WaitForFile(Path.Combine(root, field + ".bin"));
                Assert(dropped.Handled && dropped.Effects == DragDropEffects.Copy && source.Renders > 0,
                    field + " routed Drop saves into current directory");
            }
        }
        finally { window.Close(); app.Shutdown(); }
    }

    [STAThread]
    public static void Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true")
            throw new InvalidOperationException("Use an isolated GitHub Actions runner. Test replaces its clipboard.");
        Marshal.ThrowExceptionForHR(OleInitialize(IntPtr.Zero));
        string root = Path.Combine(Path.GetTempPath(), "Ferry-Virtual-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var assembly = Assembly.LoadFrom(Path.GetFullPath(args[0]));
            transfers = assembly.GetType("Ferry.VirtualFileTransfer", true);
            helper = assembly.GetType("Ferry.ClipboardHelper", true);
            Assert(!(bool)Call("HasFiles", new DataObject(DataFormats.Text, "hello")), "ignore text");
            Assert(!(bool)Call("HasFiles", new DataObject(DataFormats.FileDrop, new string[] { root })), "ordinary paths stay ordinary");
            Assert((DragDropEffects)Call("ChooseEffect", DragDropEffects.Move, true) == DragDropEffects.None, "move-only virtual drop rejected");
            Assert((DragDropEffects)Call("ChooseEffect", DragDropEffects.Copy, false) == DragDropEffects.Copy, "copy-only file source never moved");
            Assert((DragDropEffects)Call("ChooseEffect", DragDropEffects.Copy | DragDropEffects.Move, false) == DragDropEffects.Move, "same volume move preserved");

            string[] names = { "見積書.txt", "second.bin" };
            var attachments = new VirtualSource(TYMED.TYMED_ISTREAM, names);
            Marshal.ThrowExceptionForHR(OleSetClipboard(attachments));
            Assert((bool)helper.GetMethod("CanPaste").Invoke(null, null) && attachments.Renders == 0, "menu detects attachments without reading bytes");
            Assert((bool)Call("Paste", root), "Shell accepted attachment paste");
            for (int i = 0; i < names.Length; i++)
            {
                string path = Path.Combine(root, names[i]);
                WaitForFile(path);
                Assert(Convert.ToBase64String(File.ReadAllBytes(path)) == Convert.ToBase64String(VirtualSource.Payload(i)), "exact attachment bytes " + i);
            }
            Assert((attachments.LastEffect & 2) == 0 && (bool)Call("ClipboardHasFiles"), "paste leaves source and clipboard intact");

            var message = new VirtualSource(TYMED.TYMED_ISTORAGE, "message.msg");
            Marshal.ThrowExceptionForHR(OleSetClipboard(message));
            Assert((bool)Call("Paste", root), "Shell accepted compound message");
            string mail = Path.Combine(root, "message.msg");
            WaitForFile(mail);
            byte[] doc = File.ReadAllBytes(mail);
            Assert(BitConverter.ToUInt64(doc, 0) == 0xE11AB1A1E011CFD0UL &&
                Encoding.UTF8.GetString(doc).Contains("Ferry transfer payload 0"), "compound signature and embedded message data");

            string target = Directory.CreateDirectory(Path.Combine(root, "drop")).FullName;
            var drag = new VirtualSource(TYMED.TYMED_ISTREAM, "添付.txt");
            Marshal.ThrowExceptionForHR(OleSetClipboard(drag));
            // Obtain a WPF-wrapped COM provider, just as in DragEventArgs.Data.
            OleData wrapped = Clipboard.GetDataObject() as OleData;
            Assert((bool)Call("HasFiles", wrapped) && drag.Renders == 0, "WPF drag probe is lazy");
            Assert((bool)Call("CopyToFolder", wrapped, target), "WPF wrapped drop accepted");
            string dropped = Path.Combine(target, "添付.txt");
            WaitForFile(dropped);
            Assert(!File.Exists(Path.Combine(root, "添付.txt")) &&
                Convert.ToBase64String(File.ReadAllBytes(dropped)) == Convert.ToBase64String(VirtualSource.Payload(0)) &&
                (drag.LastEffect & 2) == 0, "exact drop bytes in child and no source move");
            TestWindow(assembly, Directory.CreateDirectory(Path.Combine(root, "ui")).FullName);
            Console.WriteLine("ALL VIRTUAL FILE TESTS PASS");
        }
        finally
        {
            OleSetClipboard(null);
            OleUninitialize();
            Directory.Delete(root, true);
        }
    }
}
