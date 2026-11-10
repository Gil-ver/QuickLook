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
using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.ThumbnailViewer.Providors;

/// <summary>
/// Reads the 128×128 RGBA preview that Blender stores in the TEST block near the start of a .blend file.
/// </summary>
internal class BlendProvider : AbstractProvidor
{
    private const int MaxScanBytes = 1024 * 1024;
    private const int MaxDimension = 1024;

    public override Stream ViewImage(string path)
    {
        if (!TryReadPreview(path, out var width, out var height, out var rgba))
            return null;

        // Blender stores RGBA bytes; WPF wants BGRA.
        var pixels = new byte[rgba.Length];
        for (var i = 0; i + 3 < rgba.Length; i += 4)
        {
            pixels[i] = rgba[i + 2];
            pixels[i + 1] = rgba[i + 1];
            pixels[i + 2] = rgba[i];
            pixels[i + 3] = rgba[i + 3];
        }

        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();

        // Blender stores this preview bottom-up; rotate it to match Explorer.
        var rotated = new TransformedBitmap(bitmap, new RotateTransform(180));
        rotated.Freeze();
        var output = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rotated));
        encoder.Save(output);
        output.Position = 0;
        return output;
    }

    public static bool HasPreview(string path)
    {
        return TryReadPreview(path, out _, out _, out _);
    }

    private static bool TryReadPreview(string path, out int width, out int height, out byte[] rgba)
    {
        width = 0;
        height = 0;
        rgba = null;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[(int)Math.Min(MaxScanBytes, stream.Length)];
            var read = 0;
            while (read < buffer.Length)
            {
                var count = stream.Read(buffer, read, buffer.Length - read);
                if (count <= 0)
                    break;
                read += count;
            }

            if (read < 12 || buffer[0] != (byte)'B' || buffer[1] != (byte)'L' || buffer[2] != (byte)'E' ||
                buffer[3] != (byte)'N' || buffer[4] != (byte)'D' || buffer[5] != (byte)'E' || buffer[6] != (byte)'R')
                return false;

            // Newer Blender files use 8-byte pointers; older ones use 4-byte pointers.
            return ScanBlocks(buffer, read, 8, true, out width, out height, out rgba)
                || ScanBlocks(buffer, read, 4, true, out width, out height, out rgba)
                || ScanBlocks(buffer, read, 8, false, out width, out height, out rgba)
                || ScanBlocks(buffer, read, 4, false, out width, out height, out rgba);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error reading Blender preview from {path}: {ex.Message}");
            return false;
        }
    }

    private static bool ScanBlocks(byte[] data, int length, int pointerSize, bool littleEndian,
        out int width, out int height, out byte[] rgba)
    {
        width = 0;
        height = 0;
        rgba = null;

        var headerSize = 4 + 4 + pointerSize + 4 + 4;
        var position = 12;
        var blocks = 0;

        while (position + headerSize <= length && blocks++ < 100000)
        {
            if (!IsPrintableCode(data, position))
                return false;

            var code = System.Text.Encoding.ASCII.GetString(data, position, 4);
            var blockLength = ReadInt32(data, position + 4, littleEndian);
            if (blockLength < 0)
                return false;

            var dataStart = position + headerSize;
            if ((long)dataStart + blockLength > length)
                return false;

            if (code == "TEST" && TryDecodeTest(data, dataStart, blockLength, littleEndian,
                    out width, out height, out rgba))
                return true;

            position = dataStart + blockLength;
            position = (position + 3) & ~3;
        }

        return false;
    }

    private static bool TryDecodeTest(byte[] data, int offset, int blockLength, bool littleEndian,
        out int width, out int height, out byte[] rgba)
    {
        width = 0;
        height = 0;
        rgba = null;

        if (blockLength < 8)
            return false;

        var w = ReadInt32(data, offset, littleEndian);
        var h = ReadInt32(data, offset + 4, littleEndian);
        if (w <= 0 || h <= 0 || w > MaxDimension || h > MaxDimension)
            return false;

        var bytes = (long)w * h * 4;
        if (bytes > blockLength - 8)
            return false;

        width = w;
        height = h;
        rgba = new byte[bytes];
        Buffer.BlockCopy(data, offset + 8, rgba, 0, (int)bytes);
        return true;
    }

    private static bool IsPrintableCode(byte[] data, int offset)
    {
        for (var i = 0; i < 4; i++)
        {
            var c = data[offset + i];
            if (c < 0x20 || c > 0x7E)
                return false;
        }
        return true;
    }

    private static int ReadInt32(byte[] data, int offset, bool littleEndian)
    {
        if (offset + 4 > data.Length)
            return -1;

        return littleEndian
            ? data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24)
            : (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];
    }
}
