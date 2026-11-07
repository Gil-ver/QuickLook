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
using QuickLook.Common.Plugin;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace QuickLook.Plugin.ModelViewer;

public sealed class Plugin : IViewer
{
    private static readonly HashSet<string> WellKnownExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".obj",
        ".stl",
        ".fbx",
        ".glb",
        ".gltf",
        ".ply",
    };

    private CancellationTokenSource _loadCts;
    private ModelViewerPanel _panel;

    public int Priority => 0;

    public void Init()
    {
    }

    public bool CanHandle(string path)
    {
        return !Directory.Exists(path) && WellKnownExtensions.Contains(Path.GetExtension(path));
    }

    public void Prepare(string path, ContextObject context)
    {
        context.PreferredSize = new Size(900, 700);
        context.IsBusy = true;
    }

    public void View(string path, ContextObject context)
    {
        _panel = new ModelViewerPanel();
        context.ViewerContent = _panel;
        context.Title = Path.GetFileName(path);

        var panel = _panel;

        _loadCts = new CancellationTokenSource();
        var token = _loadCts.Token;
        var maxTriangles = SettingHelper.Get("MaxModelTriangles", 1_500_000, "QuickLook.Plugin.ModelViewer");

        _ = LoadModelAsync(panel, path, maxTriangles, token, context);
    }

    private static async Task LoadModelAsync(ModelViewerPanel panel, string path, int maxTriangles,
        CancellationToken token, ContextObject context)
    {
        try
        {
            var result = await Task.Run(() => ModelLoader.Load(path, maxTriangles, token), token);

            if (token.IsCancellationRequested || panel.Dispatcher == null)
                return;

            panel.Dispatcher.Invoke(() =>
            {
                if (token.IsCancellationRequested)
                    return;

                if (result.Error != null)
                {
                    panel.ShowMessage($"Unable to load model:\n{result.Error.Message}");
                    context.IsBusy = false;
                    return;
                }

                if (result.TooLarge)
                {
                    panel.ShowMessage(
                        $"Model is too complex to preview safely ({result.Triangles:N0} triangles).\n" +
                        "Increase MaxModelTriangles in QuickLook.Plugin.ModelViewer.config if needed.");
                    context.IsBusy = false;
                    return;
                }

                if (result.Model == null)
                {
                    panel.ShowMessage("No renderable geometry found in this file.");
                    context.IsBusy = false;
                    return;
                }

                panel.SetModel(result.Model, result.Bounds,
                    $"{result.Meshes:N0} meshes, {result.Triangles:N0} triangles");
                context.Title = $"{result.Triangles:N0} triangles: {Path.GetFileName(path)}";
                context.IsBusy = false;
            });
        }
        catch (OperationCanceledException)
        {
            // Preview was switched or closed while importing
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
            if (!token.IsCancellationRequested)
            {
                panel.Dispatcher?.Invoke(() =>
                {
                    panel.ShowMessage($"Unable to load model:\n{e.Message}");
                    context.IsBusy = false;
                });
            }
        }
    }

    public void Cleanup()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = null;

        _panel?.Dispose();
        _panel = null;
    }
}
