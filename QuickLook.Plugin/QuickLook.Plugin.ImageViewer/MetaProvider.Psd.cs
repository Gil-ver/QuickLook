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

using QuickLook.Common.Helpers;
using QuickLook.Plugin.ImageViewer.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;

namespace QuickLook.Plugin.ImageViewer;

public partial class MetaProvider
{
    private Lazy<PsdReader.PsdInfo> _psdInfo;
    private bool _psdFastPath;

    private static bool IsPsdFile(string path)
    {
        var extension = Path.GetExtension(path);
        return extension.Equals(".psd", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".psb", StringComparison.OrdinalIgnoreCase);
    }

    private bool IsPsdFastPath => IsPsdFile(_path) && _psdFastPath;

    private PsdReader.PsdInfo PsdInfo => _psdInfo?.Value;

    private void InitializePsd()
    {
        _psdFastPath = SettingHelper.Get("PsdFastPath", true, "QuickLook.Plugin.ImageViewer");

        if (IsPsdFile(_path))
            _psdInfo = new Lazy<PsdReader.PsdInfo>(() => PsdReader.Read(_path),
                LazyThreadSafetyMode.ExecutionAndPublication);
    }

    private Size TryGetPsdSize()
    {
        var info = PsdInfo;
        return info == null ? Size.Empty : new Size(info.Width, info.Height);
    }

    private byte[] TryGetPsdThumbnail()
    {
        return PsdInfo?.Thumbnail ?? [];
    }

    private SortedDictionary<string, (string, string)> GetPsdExif()
    {
        var info = PsdInfo;
        if (info == null)
            return _cache;

        _cache["_.Size.Width"] = ("Width", info.Width.ToString());
        _cache["_.Size.Height"] = ("Height", info.Height.ToString());
        _cache["Psd.FileType"] = ("File Type", info.Version == 2 ? "PSB" : "PSD");
        _cache["Psd.ColorMode"] = ("Color Mode", GetColorModeName(info.ColorMode));
        _cache["Psd.BitDepth"] = ("Bit Depth", $"{info.Depth} bit");
        _cache["Psd.Channels"] = ("Channels", info.Channels.ToString());

        return _cache;
    }

    private static string GetColorModeName(int colorMode)
    {
        return colorMode switch
        {
            0 => "Bitmap",
            1 => "Grayscale",
            2 => "Indexed",
            3 => "RGB",
            4 => "CMYK",
            7 => "Multichannel",
            8 => "Duotone",
            9 => "Lab",
            _ => $"Unknown ({colorMode})",
        };
    }
}
