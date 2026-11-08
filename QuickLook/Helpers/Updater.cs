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

using Newtonsoft.Json;
using QuickLook.Common.Helpers;
using QuickLook.Controls;
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;

namespace QuickLook.Helpers;

internal class Updater
{
    private const string DefaultReleaseUrl = "https://github.com/Gil-ver/QuickLook/releases/latest";

    private const string DefaultManifestUrl =
        "https://raw.githubusercontent.com/Gil-ver/QuickLook/release/update.json";

    // "silent" indicates whether this check was automatic/background.
    // When "silent" is true, do not open or invoke UI that shows
    // the full markdown release notes. Only show detailed release
    // notes when the check is user-initiated (silent == false).
    public static void CheckForUpdates(bool silent = false)
    {
        if (App.IsUWP)
        {
            if (!silent)
                Process.Start("ms-windows-store://pdp/?productid=9NV4BS3L1H4S");

            return;
        }

        var manifestUrl = SettingHelper.Get("UpdateManifestUrl", DefaultManifestUrl);
        if (string.IsNullOrWhiteSpace(manifestUrl))
            return;

        _ = Task.Run(() =>
        {
            try
            {
                var json = DownloadJson(manifestUrl);
                var nVersion = (string)json["version"];
                var releaseUrl = (string)json["url"] ?? DefaultReleaseUrl;

                if (!Version.TryParse(nVersion, out var remoteVersion))
                    return;

                if (remoteVersion <= Assembly.GetExecutingAssembly().GetName().Version)
                {
                    if (!silent)
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                            TrayIconManager.ShowNotification(string.Empty,
                                TranslationHelper.Get("Update_NoUpdate")));
                    }
                    return;
                }

                Application.Current.Dispatcher.Invoke(() =>
                {
                    TrayIconManager.ShowNotification(string.Empty,
                        string.Format(TranslationHelper.Get("Update_Found"), nVersion),
                        timeout: 20000,
                        clickEvent: () => Process.Start(releaseUrl));
                });
            }
            catch (Exception e)
            {
                Debug.WriteLine(e.Message);
                Application.Current.Dispatcher.Invoke(
                    () => TrayIconManager.ShowNotification(string.Empty,
                        string.Format(TranslationHelper.Get("Update_Error"), e.Message)));
            }
        });
    }

    private static dynamic DownloadJson(string url)
    {
        var web = new WebClientEx(15 * 1000)
        {
            Proxy = WebRequest.DefaultWebProxy,
            Credentials = CredentialCache.DefaultCredentials
        };
        web.Headers.Add(HttpRequestHeader.UserAgent, "curl/8.20.0");

        var response = web.DownloadDataStream(url);
        var json = JsonConvert.DeserializeObject<dynamic>(new StreamReader(response).ReadToEnd());
        return json;
    }
}
