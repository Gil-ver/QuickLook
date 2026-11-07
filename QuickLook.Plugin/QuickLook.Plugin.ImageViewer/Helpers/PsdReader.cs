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

namespace QuickLook.Plugin.ImageViewer.Helpers;

internal static class PsdReader
{
    private const uint FileSignature = 0x38425053;  // '8BPS'
    private const uint ResourceSignature = 0x3842494D;  // '8BIM'
    private const uint MaxThumbnailSize = 4 * 1024 * 1024;

    private const ushort ResourceIdThumbnailOld = 1033;
    private const ushort ResourceIdThumbnail = 1036;

    internal sealed class PsdInfo
    {
        public int Version { get; set; }  // 1 = PSD, 2 = PSB
        public int Channels { get; set; }
        public int Height { get; set; }
        public int Width { get; set; }
        public int Depth { get; set; }
        public int ColorMode { get; set; }
        public byte[] Thumbnail { get; set; }
    }

    public static PsdInfo Read(string path)
    {
        PsdInfo info = null;

        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length < 26)
                return null;

            using var reader = new BinaryReader(stream);

            if (ReadUInt32(reader) != FileSignature)
                return null;

            info = new PsdInfo
            {
                Version = ReadUInt16(reader),
            };

            if (info.Version != 1 && info.Version != 2)
                return null;

            Skip(stream, 6);  // reserved

            info.Channels = ReadUInt16(reader);
            info.Height = (int)ReadUInt32(reader);
            info.Width = (int)ReadUInt32(reader);
            info.Depth = ReadUInt16(reader);
            info.ColorMode = ReadUInt16(reader);

            if (info.Width <= 0 || info.Height <= 0)
                return null;

            var colorModeLength = ReadUInt32(reader);
            if (!TrySkip(stream, colorModeLength))
                return info;

            var resourcesLength = ReadUInt32(reader);
            var resourcesEnd = stream.Position + resourcesLength;
            if (resourcesEnd > stream.Length)
                return info;

            while (stream.Position + 12 <= resourcesEnd)
            {
                if (ReadUInt32(reader) != ResourceSignature)
                    break;

                var resourceId = ReadUInt16(reader);

                var nameLength = reader.ReadByte();
                if (!TrySkip(stream, nameLength))
                    break;
                if ((1 + nameLength) % 2 != 0)
                    Skip(stream, 1);

                var dataSize = ReadUInt32(reader);
                var dataStart = stream.Position;
                if (dataStart + dataSize > resourcesEnd)
                    break;

                if (resourceId == ResourceIdThumbnail)
                {
                    var thumbnail = ReadThumbnail(reader, dataSize);
                    if (thumbnail != null)
                        info.Thumbnail = thumbnail;
                }
                else if (resourceId == ResourceIdThumbnailOld && info.Thumbnail == null)
                {
                    info.Thumbnail = ReadThumbnail(reader, dataSize);
                }

                stream.Seek(dataStart + dataSize + (dataSize % 2), SeekOrigin.Begin);
            }

            return info;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return info;
        }
    }

    private static byte[] ReadThumbnail(BinaryReader reader, uint dataSize)
    {
        if (dataSize < 28)
            return null;

        var format = ReadUInt32(reader);
        ReadUInt32(reader);  // width
        ReadUInt32(reader);  // height
        ReadUInt32(reader);  // width bytes
        ReadUInt32(reader);  // total size
        var compressedSize = ReadUInt32(reader);
        ReadUInt16(reader);  // bits per pixel
        ReadUInt16(reader);  // planes

        if (format != 1)  // only JPEG thumbnails are supported here
            return null;

        var remaining = dataSize - 28;
        var length = compressedSize > 0 && compressedSize <= remaining ? compressedSize : remaining;
        if (length < 2 || length > MaxThumbnailSize)
            return null;

        var data = reader.ReadBytes((int)length);
        if (data.Length < 2 || data[0] != 0xFF || data[1] != 0xD8)  // JPEG SOI
            return null;

        return data;
    }

    private static ushort ReadUInt16(BinaryReader reader)
    {
        var b = reader.ReadBytes(2);
        if (b.Length < 2)
            throw new EndOfStreamException();

        return (ushort)((b[0] << 8) | b[1]);
    }

    private static uint ReadUInt32(BinaryReader reader)
    {
        var b = reader.ReadBytes(4);
        if (b.Length < 4)
            throw new EndOfStreamException();

        return (uint)((b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3]);
    }

    private static void Skip(Stream stream, long count)
    {
        if (!TrySkip(stream, count))
            throw new EndOfStreamException();
    }

    private static bool TrySkip(Stream stream, long count)
    {
        if (count < 0 || stream.Position + count > stream.Length)
            return false;

        stream.Seek(count, SeekOrigin.Current);
        return true;
    }
}
