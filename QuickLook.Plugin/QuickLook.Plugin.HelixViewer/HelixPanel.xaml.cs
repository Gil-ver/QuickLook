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
using System.Windows.Input;
using System.Windows.Media.Media3D;

namespace QuickLook.Plugin.HelixViewer;

public partial class HelixPanel : UserControl
{
    private bool _disposed;
    private bool _dragging;
    private Point _lastPoint;
    private Point3D _target;
    private double _distance = 5d;
    private double _radius = 1d;
    private double _yaw;
    private double _pitch;

    public HelixPanel()
    {
        InitializeComponent();

        PreviewMouseDown += OnMouseDown;
        PreviewMouseMove += OnMouseMove;
        PreviewMouseUp += OnMouseUp;
        PreviewMouseWheel += OnMouseWheel;
        LostMouseCapture += OnLostMouseCapture;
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
            FitCamera(model.Bounds);
            thumbnailImage.Visibility = Visibility.Collapsed;
            loadingPanel.Visibility = Visibility.Collapsed;
            errorInfo.Visibility = Visibility.Collapsed;
            viewer.Visibility = Visibility.Visible;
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

    private void FitCamera(Rect3D bounds)
    {
        if (bounds.IsEmpty)
            return;

        _target = new Point3D(
            bounds.X + bounds.SizeX / 2d,
            bounds.Y + bounds.SizeY / 2d,
            bounds.Z + bounds.SizeZ / 2d);

        _radius = Math.Sqrt(
            bounds.SizeX * bounds.SizeX +
            bounds.SizeY * bounds.SizeY +
            bounds.SizeZ * bounds.SizeZ) / 2d;
        if (_radius <= 0d)
            _radius = 1d;

        _distance = _radius * 3.5d;
        _yaw = 0d;
        _pitch = IsFlatModel(bounds) ? 0.9d : 0d;

        camera.NearPlaneDistance = Math.Max(0.001d, _radius / 1000d);
        camera.FarPlaneDistance = Math.Max(100d, _radius * 100d);
        UpdateCamera();
    }

    private static bool IsFlatModel(Rect3D bounds)
    {
        var horizontal = Math.Max(bounds.SizeX, bounds.SizeZ);
        return horizontal > 0d && bounds.SizeY < horizontal * 0.15d;
    }

    private void UpdateCamera()
    {
        var cosPitch = Math.Cos(_pitch);
        var offset = new Vector3D(
            _distance * cosPitch * Math.Sin(_yaw),
            _distance * Math.Sin(_pitch),
            _distance * cosPitch * Math.Cos(_yaw));

        camera.Position = _target + offset;
        camera.LookDirection = _target - camera.Position;
        camera.UpDirection = new Vector3D(0, 1, 0);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        if (viewer.Visibility != Visibility.Visible || modelVisual.Content == null)
            return;

        _dragging = true;
        _lastPoint = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragging)
            return;

        var point = e.GetPosition(this);
        var dx = point.X - _lastPoint.X;
        var dy = point.Y - _lastPoint.Y;
        _lastPoint = point;

        _yaw -= dx * 0.008d;
        _pitch = Math.Max(-1.48d, Math.Min(1.48d, _pitch + dy * 0.008d));
        UpdateCamera();
        e.Handled = true;
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        _dragging = false;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    private void OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        _dragging = false;
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (viewer.Visibility != Visibility.Visible || modelVisual.Content == null)
            return;

        var factor = Math.Pow(0.9d, e.Delta / 120d);
        _distance = Math.Max(_radius * 0.01d, Math.Min(_radius * 200d, _distance * factor));
        UpdateCamera();
        e.Handled = true;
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
