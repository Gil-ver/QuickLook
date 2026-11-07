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
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Media3D;

namespace QuickLook.Plugin.ModelViewer;

public partial class ModelViewerPanel : UserControl
{
    private Point _lastPoint;
    private Point3D _target;
    private double _distance = 5d;
    private double _radius = 1d;
    private double _yaw;
    private double _pitch = -0.35d;
    private bool _orbiting;
    private bool _panning;
    private Model3DGroup _model;

    public ModelViewerPanel()
    {
        InitializeComponent();

        PreviewMouseDown += OnMouseDown;
        PreviewMouseUp += OnMouseUp;
        PreviewMouseMove += OnMouseMove;
        PreviewMouseWheel += OnMouseWheel;
    }

    public void SetModel(Model3DGroup model, Rect3D bounds, string info)
    {
        _model = model;
        ModelVisual.Content = model;
        Status.Text = info;
        Status.Visibility = Visibility.Collapsed;

        FitView(bounds);
        Focus();
    }

    public void ShowMessage(string message)
    {
        _model = null;
        ModelVisual.Content = null;
        Status.Text = message;
        Status.Visibility = Visibility.Visible;
    }

    public void Dispose()
    {
        ReleaseMouseCapture();
        ModelVisual.Content = null;
        _model = null;
    }

    private void FitView(Rect3D bounds)
    {
        if (_model == null)
            return;

        if (bounds.IsEmpty)
            bounds = _model.Bounds;
        if (bounds.IsEmpty)
            return;

        var center = new Point3D(
            bounds.X + bounds.SizeX / 2d,
            bounds.Y + bounds.SizeY / 2d,
            bounds.Z + bounds.SizeZ / 2d);

        var radius = Math.Sqrt(
            bounds.SizeX * bounds.SizeX +
            bounds.SizeY * bounds.SizeY +
            bounds.SizeZ * bounds.SizeZ) / 2d;

        _radius = radius <= 0d ? 1d : radius;
        _target = center;
        _distance = _radius * 4.5d;
        _yaw = 0.65d;
        _pitch = 0.35d;

        Camera.NearPlaneDistance = Math.Max(0.000001d, _radius / 1000d);
        Camera.FarPlaneDistance = Math.Max(100d, _radius * 100d);

        UpdateCamera();
    }

    private void UpdateCamera()
    {
        var cosPitch = Math.Cos(_pitch);
        var offset = new Vector3D(
            _distance * cosPitch * Math.Sin(_yaw),
            _distance * Math.Sin(_pitch),
            _distance * cosPitch * Math.Cos(_yaw));

        Camera.Position = _target + offset;
        Camera.LookDirection = _target - Camera.Position;
        Camera.UpDirection = new Vector3D(0, 1, 0);
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        Focus();

        _lastPoint = e.GetPosition(Viewport);

        if (e.ChangedButton == MouseButton.Left)
        {
            _orbiting = true;
            CaptureMouse();
        }
        else if (e.ChangedButton == MouseButton.Right || e.ChangedButton == MouseButton.Middle)
        {
            _panning = true;
            CaptureMouse();
        }

        if (e.ClickCount == 2)
        {
            _orbiting = false;
            _panning = false;
            ReleaseMouseCapture();
            if (_model != null)
                FitView(_model.Bounds);
        }
    }

    private void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        _orbiting = false;
        _panning = false;
        ReleaseMouseCapture();
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (_model == null || (!_orbiting && !_panning))
            return;

        var point = e.GetPosition(Viewport);
        var dx = point.X - _lastPoint.X;
        var dy = point.Y - _lastPoint.Y;
        _lastPoint = point;

        if (_orbiting)
        {
            _yaw -= dx * 0.01d;
            _pitch = Math.Max(-1.48d, Math.Min(1.48d, _pitch + dy * 0.01d));
            UpdateCamera();
        }
        else if (_panning)
        {
            var look = Camera.LookDirection;
            look.Normalize();

            var right = Vector3D.CrossProduct(look, Camera.UpDirection);
            right.Normalize();

            var up = Vector3D.CrossProduct(right, look);
            up.Normalize();

            var scale = _distance * 0.0016d;
            _target += right * (-dx * scale) + up * (dy * scale);
            UpdateCamera();
        }
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_model == null)
            return;

        var factor = Math.Pow(0.9d, e.Delta / 120d);
        _distance = Math.Max(_radius * 0.01d, Math.Min(_radius * 200d, _distance * factor));
        UpdateCamera();
        e.Handled = true;
    }
}
