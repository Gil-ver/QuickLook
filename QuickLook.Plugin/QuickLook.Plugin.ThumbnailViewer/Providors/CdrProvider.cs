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

using PureSharpCompress.Archives.Zip;
using QuickLook.Common.Helpers;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace QuickLook.Plugin.ThumbnailViewer.Providors;

internal class CdrProvider : AbstractProvidor
{
    public static bool HasPreview(string path)
    {
        try
        {
            using ZipArchive archive = ZipArchive.Open(path, new());
            return archive.Entries.Any(e =>
                string.Equals(e.Key, "previews/thumbnail.png", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Key, "previews/page1.png", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error checking CDR preview from {path}: {ex.Message}");
            return false;
        }
    }

    public override Stream ViewImage(string path)
    {
        try
        {
            using ZipArchive archive = ZipArchive.Open(path, new());

            var entry = archive.Entries.FirstOrDefault(e =>
                            string.Equals(e.Key, "previews/thumbnail.png", StringComparison.OrdinalIgnoreCase))
                        ?? archive.Entries.FirstOrDefault(e =>
                            string.Equals(e.Key, "previews/page1.png", StringComparison.OrdinalIgnoreCase));

            if (entry is null)
                return null;

            var ms = new MemoryStream();
            using (var stream = entry.OpenEntryStream())
                stream.CopyTo(ms);

            ms.Position = 0;
            return ms;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Error reading thumbnail from {path}: {ex.Message}");
            ProcessHelper.WriteLog(ex.ToString());
        }

        return null;
    }
}
