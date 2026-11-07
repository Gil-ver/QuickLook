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

using QuickLook.Common.Plugin;
using QuickLook.MediaInfo;
using QuickLook.MediaInfo.Core;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;

namespace QuickLook.Plugin.VideoViewer;

public sealed class Plugin : IViewer
{
    // Probing every file with MediaInfo blocks the UI while matching plugins.
    // Only known media extensions are probed; other files fall through quickly.
    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".3g2", ".3gp", ".aac", ".ac3", ".aif", ".aiff", ".alac", ".amr", ".ape", ".asf", ".au",
        ".avi", ".bik", ".cda", ".dff", ".divx", ".drc", ".dsf", ".dts", ".dv", ".dvr-ms", ".eac3",
        ".f4v", ".flac", ".flv", ".gifv", ".m1v", ".m2p", ".m2t", ".m2ts", ".m2v", ".m3u", ".m3u8",
        ".m4a", ".m4b", ".m4v", ".mid", ".midi", ".mk3d", ".mka", ".mkv", ".mov", ".mp2", ".mp2v",
        ".mp3", ".mp4", ".mp4v", ".mpc", ".mpe", ".mpeg", ".mpg", ".mpv", ".mts", ".mxf", ".oga",
        ".ogg", ".ogm", ".ogv", ".opus", ".qt", ".ra", ".rm", ".rmvb", ".spx", ".tak", ".ts",
        ".tta", ".vob", ".viv", ".wav", ".webm", ".wma", ".wmv", ".wtv", ".wv", ".xvid", ".yuv",
    };

    private static readonly MediaInfoNative _mediaInfo;

    private static readonly object MediaInfoLock = new();

    private ViewerPanel _vp;

    public int Priority => -3;

    static Plugin()
    {
        _mediaInfo = new(Path.Combine(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location),
            Environment.Is64BitProcess ? @"runtimes\win-x64\native\" : @"runtimes\win-x86\native\"));
        _mediaInfo.Option("Cover_Data", "base64");
    }

    public void Init()
    {
        // Remove legacy LAV hardware acceleration settings
        // https://github.com/QL-Win/QuickLook/issues/1928
#if false
        QLVRegistry.Register();
#endif
    }

    public bool CanHandle(string path)
    {
        if (Directory.Exists(path))
            return false;

        var extension = Path.GetExtension(path);
        if (!MediaExtensions.Contains(extension) && !LooksLikeMediaHeader(path))
            return false;

        try
        {
            lock (MediaInfoLock)
            {
                _mediaInfo.Open(path);
                string videoCodec = _mediaInfo.Get(StreamKind.Video, 0, "Format");
                string audioCodec = _mediaInfo.Get(StreamKind.Audio, 0, "Format");
                // Note MediaInfo.Close seems to close the dll and you have to re-create the MediaInfo
                //      object like in the static class constructor above. Any call to Get methods etc.
                //      will result in a "Unable to load MediaInfo library" error.
                // Ref: https://github.com/MediaArea/MediaInfoLib/blob/master/Source/MediaInfoDLL/MediaInfoDLL.cs
                // Pretty sure it doesn't leak when opening another file as the c++ code calls Close on Open
                // Ref: https://github.com/MediaArea/MediaInfoLib/blob/master/Source/MediaInfo/MediaInfo_Internal.cpp
                if (videoCodec == "Unable to load MediaInfo library") // should not happen
                {
                    return false;
                }
                if (!string.IsNullOrWhiteSpace(videoCodec) || !string.IsNullOrWhiteSpace(audioCodec))
                {
                    return true;
                }
            }
        }
        catch
        {
            // return false;
        }

        return false;
    }

    /// <summary>
    /// Cheap signature sniff for media files without a known extension. The full MediaInfo
    /// probe is left to the extension-based path.
    /// </summary>
    private static bool LooksLikeMediaHeader(string path)
    {
        try
        {
            var buffer = new byte[16];
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var read = stream.Read(buffer, 0, buffer.Length);
            if (read < 4)
                return false;

            bool Match(int offset, params byte[] signature)
            {
                if (offset + signature.Length > read)
                    return false;
                for (var i = 0; i < signature.Length; i++)
                    if (buffer[offset + i] != signature[i])
                        return false;
                return true;
            }

            // ISO base media (MP4/MOV/3GP/M4V)
            if (Match(4, (byte)'f', (byte)'t', (byte)'y', (byte)'p'))
                return true;

            // RIFF containers (AVI/WAVE)
            if (Match(0, (byte)'R', (byte)'I', (byte)'F', (byte)'F'))
                return true;

            if (Match(0, (byte)'O', (byte)'g', (byte)'g', (byte)'S') ||   // Ogg
                Match(0, 0x1A, 0x45, 0xDF, 0xA3) ||                       // Matroska/WebM
                Match(0, (byte)'F', (byte)'L', (byte)'V') ||              // FLV
                Match(0, (byte)'f', (byte)'L', (byte)'a', (byte)'C') ||   // FLAC
                Match(0, (byte)'F', (byte)'O', (byte)'R', (byte)'M') ||   // AIFF
                Match(0, 0x30, 0x26, 0xB2, 0x75) ||                       // ASF/WMV/WMA
                Match(0, (byte)'I', (byte)'D', (byte)'3') ||              // MP3 with ID3
                Match(0, 0x47) ||                                         // MPEG-TS
                Match(0, 0x00, 0x00, 0x01))                               // MPEG-PS
                return true;
        }
        catch
        {
            // Unreadable file; let the remaining plugins decide.
        }

        return false;
    }

    /// <summary>
    /// Configures the preview window, accounting for video dimensions and rotation.
    /// </summary>
    public void Prepare(string path, ContextObject context)
    {
        string videoCodec;
        int width;
        int height;
        double rotation;

        lock (MediaInfoLock)
        {
            videoCodec = _mediaInfo.Get(StreamKind.Video, 0, "Format");
            int.TryParse(_mediaInfo.Get(StreamKind.Video, 0, "Width"), out width);
            int.TryParse(_mediaInfo.Get(StreamKind.Video, 0, "Height"), out height);
            // Parse "90.000" as 90 in every culture, avoiding 90000 (de-DE) or 0 (ru-RU).
            double.TryParse(_mediaInfo.Get(StreamKind.Video, 0, "Rotation"), NumberStyles.Float, CultureInfo.InvariantCulture, out rotation);
        }

        if (!string.IsNullOrWhiteSpace(videoCodec)) // video
        {
            var windowSize = new Size
            {
                Width = Math.Max(100, width == 0 ? 1366 : width),
                Height = Math.Max(100, height == 0 ? 768 : height)
            };

            if (rotation % 180 != 0)
                windowSize = new Size(windowSize.Height, windowSize.Width);

            context.SetPreferredSizeFit(windowSize, 0.8);

            context.TitlebarAutoHide = true;
            context.Theme = Themes.Dark;
            context.TitlebarBlurVisibility = true;
        }
        else // audio
        {
            context.PreferredSize = new Size(500, 300);

            context.CanResize = false;
            context.TitlebarAutoHide = false;
            context.TitlebarBlurVisibility = false;
            context.TitlebarColourVisibility = false;
        }

        context.TitlebarOverlap = true;
    }

    public void View(string path, ContextObject context)
    {
        _vp = new ViewerPanel(context);

        context.ViewerContent = _vp;

        context.Title = $"{Path.GetFileName(path)}";

        _vp.LoadAndPlay(path, _mediaInfo);
    }

    public void Cleanup()
    {
        _vp?.Dispose();
        _vp = null;
    }
}
