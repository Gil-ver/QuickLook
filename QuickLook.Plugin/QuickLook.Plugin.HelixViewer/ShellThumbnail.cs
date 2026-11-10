// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLook program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.HelixViewer;

/// <summary>
/// Reads a real Windows Explorer thumbnail. ThumbnailOnly avoids turning a missing
/// preview into a generic file-type icon.
/// </summary>
internal static class ShellThumbnail
{
    private const string IShellItem2Guid = "7E9FB0D3-919F-4307-AB2E-9B1860310C93";

    [Flags]
    private enum ThumbnailOptions
    {
        BiggerSizeOk = 0x01,
        ThumbnailOnly = 0x08,
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string path,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem shellItem);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    public static BitmapSource TryGet(string path, int size)
    {
        var hBitmap = GetHBitmap(path, size, size, ThumbnailOptions.ThumbnailOnly | ThumbnailOptions.BiggerSizeOk);
        if (hBitmap == IntPtr.Zero)
            return null;

        try
        {
            var bitmap = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    private static IntPtr GetHBitmap(string path, int width, int height, ThumbnailOptions options)
    {
        var shellItem2Guid = new Guid(IShellItem2Guid);
        var result = SHCreateItemFromParsingName(path, IntPtr.Zero, ref shellItem2Guid, out var shellItem);
        if (result != 0 || shellItem == null)
            return IntPtr.Zero;

        try
        {
            var size = new NativeSize { Width = width, Height = height };
            var hr = ((IShellItemImageFactory)shellItem).GetImage(size, options, out var hBitmap);
            return hr == 0 ? hBitmap : IntPtr.Zero;
        }
        finally
        {
            Marshal.ReleaseComObject(shellItem);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid,
            [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);

        void GetParent(out IShellItem ppsi);

        void GetDisplayName(SIGDN sigdnName, out IntPtr ppszName);

        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);

        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    private enum SIGDN : uint
    {
        NORMALDISPLAY = 0,
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage([In, MarshalAs(UnmanagedType.Struct)] NativeSize size,
            [In] ThumbnailOptions flags, [Out] out IntPtr phbm);
    }
}
