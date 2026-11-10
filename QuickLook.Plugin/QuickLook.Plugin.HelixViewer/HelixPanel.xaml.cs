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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace QuickLook.Plugin.HelixViewer;

public partial class HelixPanel : UserControl
{
    private bool _disposed;

    public HelixPanel()
    {
        InitializeComponent();
    }

    public async Task LoadAsync(string path, CancellationToken cancellationToken)
    {
        ShowLoading(Path.GetFileName(path));

        try
        {
            // A real Explorer thumbnail is shown immediately while the model is parsed.
            var thumbnail = await Task.Run(() => ShellThumbnail.TryGet(path, 512), cancellationToken);
            if (cancellationToken.IsCancellationRequested || _disposed)
                return;

            if (thumbnail != null)
            {
                thumbnailImage.Source = thumbnail;
                thumbnailImage.Visibility = Visibility.Visible;
                loadingText.Text = $"Loading 3D model...\n{Path.GetFileName(path)}";
            }

            var model = await Task.Run(() => HelixModelLoader.Load(path, cancellationToken), cancellationToken);
            if (cancellationToken.IsCancellationRequested || _disposed)
                return;

            modelVisual.Content = model;
            thumbnailImage.Visibility = Visibility.Collapsed;
            loadingPanel.Visibility = Visibility.Collapsed;
            errorInfo.Visibility = Visibility.Collapsed;
            viewer.Visibility = Visibility.Visible;

            Dispatcher.BeginInvoke(new Action(() => viewer.ZoomExtents()), DispatcherPriority.Loaded);
        }
        catch (OperationCanceledException)
        {
            // Preview was switched or closed
        }
        catch (Exception e)
        {
            ShowError(e.Message);
        }
    }

    public void Dispose()
    {
        _disposed = true;
        modelVisual.Content = null;
        thumbnailImage.Source = null;
    }

    private void ShowLoading(string fileName)
    {
        viewer.Visibility = Visibility.Collapsed;
        thumbnailImage.Visibility = Visibility.Collapsed;
        errorInfo.Visibility = Visibility.Collapsed;
        loadingPanel.Visibility = Visibility.Visible;
        loadingText.Text = $"Loading 3D model...\n{fileName}";
    }

    private void ShowError(string message)
    {
        viewer.Visibility = Visibility.Collapsed;
        thumbnailImage.Visibility = Visibility.Collapsed;
        loadingPanel.Visibility = Visibility.Collapsed;
        errorInfo.Text = message;
        errorInfo.Visibility = Visibility.Visible;
    }
}
