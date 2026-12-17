using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows;
using OleData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Ferry
{
    // Keep the provider's indexed FileContents (including IStorage for messages)
    // intact. The filesystem Shell drop target owns naming, conflicts and I/O.
    internal static class VirtualFileTransfer
    {
        private const uint Copy = 1, LeftButton = 1, Control = 8;
        private const int Cancelled = unchecked((int)0x800704C7);
        private const int DragDropCancel = 0x40101;
        private static readonly int UnicodeDescriptor = DataFormats.GetDataFormat("FileGroupDescriptorW").Id;
        private static readonly int AnsiDescriptor = DataFormats.GetDataFormat("FileGroupDescriptor").Id;

        [DllImport("user32.dll")]
        private static extern bool IsClipboardFormatAvailable(int format);

        [DllImport("ole32.dll")]
        private static extern int OleGetClipboard(out OleData data);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr context,
            ref Guid iid, out IShellItem item);

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IDropTarget target);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PointL { public int X, Y; }

        [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDropTarget
        {
            [PreserveSig] int DragEnter(OleData data, uint keys, PointL point, ref uint effect);
            [PreserveSig] int DragOver(uint keys, PointL point, ref uint effect);
            [PreserveSig] int DragLeave();
            [PreserveSig] int Drop(OleData data, uint keys, PointL point, ref uint effect);
        }

        internal static bool ClipboardHasFiles()
        {
            return IsClipboardFormatAvailable(UnicodeDescriptor) || IsClipboardFormatAvailable(AnsiDescriptor);
        }

        // DragOver must never render attachments. Some providers can only supply
        // FileContents when queried with an actual index, not the default -1.
        private static bool Offers(OleData data, int format)
        {
            FORMATETC request = new FORMATETC {
                cfFormat = unchecked((short)format), dwAspect = DVASPECT.DVASPECT_CONTENT,
                lindex = -1, tymed = TYMED.TYMED_HGLOBAL
            };
            try { return data.QueryGetData(ref request) == 0; }
            catch (COMException) { return false; }
        }

        internal static bool HasFiles(OleData data)
        {
            return data != null && (Offers(data, UnicodeDescriptor) || Offers(data, AnsiDescriptor));
        }

        internal static bool Paste(string destination)
        {
            OleData data = null;
            try
            {
                Marshal.ThrowExceptionForHR(OleGetClipboard(out data));
                if (!HasFiles(data)) throw new IOException("The clipboard no longer contains virtual files.");
                return CopyToFolder(data, destination);
            }
            finally
            {
                if (data != null && Marshal.IsComObject(data)) Marshal.ReleaseComObject(data);
            }
        }

        // Run on the calling STA during Drop. The source can revoke its data as
        // soon as Drop returns. Never acknowledge Move or replay a partial drop.
        internal static bool CopyToFolder(OleData data, string destination)
        {
            if (data == null) throw new ArgumentNullException("data");
            if (string.IsNullOrEmpty(destination) || !Path.IsPathRooted(destination) || !Directory.Exists(destination))
                throw new DirectoryNotFoundException("The destination folder is unavailable.");

            Guid shellItem = typeof(IShellItem).GUID;
            Guid handler = new Guid("3981E225-F559-11D3-8E3A-00C04F6837D5"); // BHID_SFUIObject
            Guid dropTarget = typeof(IDropTarget).GUID;
            IShellItem folder = null;
            IDropTarget target = null;
            bool entered = false;
            try
            {
                Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(destination, IntPtr.Zero, ref shellItem, out folder));
                Marshal.ThrowExceptionForHR(folder.BindToHandler(IntPtr.Zero, ref handler, ref dropTarget, out target));
                PointL point = new PointL();
                uint effect = Copy;
                int hr = target.DragEnter(data, LeftButton | Control, point, ref effect);
                Marshal.ThrowExceptionForHR(hr);
                entered = true;
                if ((effect & Copy) == 0)
                    throw new IOException("Windows cannot copy these items to this folder. Try Save As in the source application.");

                effect = Copy;
                entered = false; // Drop ends the session, even when cancelled.
                hr = target.Drop(data, Control, point, ref effect);
                if (hr == Cancelled || hr == DragDropCancel) return false;
                Marshal.ThrowExceptionForHR(hr);
                return (effect & Copy) != 0;
            }
            finally
            {
                if (entered) target.DragLeave();
                if (target != null) Marshal.ReleaseComObject(target);
                if (folder != null) Marshal.ReleaseComObject(folder);
            }
        }

        internal static DragDropEffects ChooseEffect(DragDropEffects allowed, bool copyPreferred)
        {
            if (copyPreferred) return allowed & DragDropEffects.Copy;
            if ((allowed & DragDropEffects.Move) != 0) return DragDropEffects.Move;
            return allowed & DragDropEffects.Copy;
        }
    }
}
