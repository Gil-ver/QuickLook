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

using Assimp;
using PcdSharp.IO;
using PcdSharp.Struct;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace QuickLook.Plugin.HelixViewer;

/// <summary>
/// Builds frozen WPF geometry on a worker thread so the viewport can switch immediately.
/// </summary>
internal static class HelixModelLoader
{
    private static readonly System.Windows.Media.Media3D.Material ModelMaterial = CreateMaterial();

    private static System.Windows.Media.Media3D.Material CreateMaterial(Color? color = null)
    {
        var material = new DiffuseMaterial(new SolidColorBrush(color ?? Color.FromRgb(0xA0, 0xA0, 0xA0)));
        material.Freeze();
        return material;
    }

    public static Model3DGroup Load(string path, CancellationToken cancellationToken)
    {
        AssimpNative.Load();

        if (Path.GetExtension(path).Equals(".pcd", StringComparison.OrdinalIgnoreCase))
            return LoadPointCloud(path, cancellationToken);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var context = new AssimpContext();
        var scene = context.ImportFileFromStream(
            stream, PostProcessSteps.Triangulate, Path.GetExtension(path));

        var geometries = new MeshGeometry3D[scene.MeshCount];

        for (var i = 0; i < scene.MeshCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            geometries[i] = CreateGeometry(scene.Meshes[i]);
        }

        var group = new Model3DGroup();

        if (scene.RootNode != null)
        {
            AddNode(scene.RootNode, Matrix4x4.Identity, geometries, group, cancellationToken);
        }
        else
        {
            for (var i = 0; i < geometries.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddMesh(geometries[i], Transform3D.Identity, group);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (group.Children.Count == 0)
            throw new InvalidOperationException("No renderable geometry found in this file.");

        group.Freeze();
        return group;
    }

    private static MeshGeometry3D CreateGeometry(Mesh mesh)
    {
        if (mesh.VertexCount == 0)
            return null;

        var geometry = new MeshGeometry3D
        {
            Positions = [.. mesh.Vertices.Select(v => new Point3D(v.X, v.Y, v.Z))],
            TriangleIndices = [.. mesh.GetIndices()],
        };

        if (mesh.Normals.Count == mesh.VertexCount)
        {
            geometry.Normals = [.. mesh.Normals.Select(n =>
                new System.Windows.Media.Media3D.Vector3D(n.X, n.Y, n.Z))];
        }

        geometry.Freeze();
        return geometry;
    }

    private static void AddNode(
        Node node,
        Matrix4x4 parentTransform,
        MeshGeometry3D[] geometries,
        Model3DGroup group,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var worldTransform = parentTransform * node.Transform;
        var matrixTransform = new MatrixTransform3D(ToMatrix3D(worldTransform));
        matrixTransform.Freeze();

        foreach (var meshIndex in node.MeshIndices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (meshIndex < 0 || meshIndex >= geometries.Length)
                continue;

            AddMesh(geometries[meshIndex], matrixTransform, group);
        }

        foreach (var child in node.Children)
        {
            AddNode(child, worldTransform, geometries, group, cancellationToken);
        }
    }

    private static void AddMesh(
        MeshGeometry3D geometry,
        Transform3D transform,
        Model3DGroup group)
    {
        if (geometry == null)
            return;

        var model = new GeometryModel3D
        {
            Geometry = geometry,
            Material = ModelMaterial,
            BackMaterial = ModelMaterial,
            Transform = transform,
        };
        model.Freeze();
        group.Children.Add(model);
    }

    private static Matrix3D ToMatrix3D(Matrix4x4 matrix)
    {
        return new Matrix3D(
            matrix.A1, matrix.B1, matrix.C1, matrix.D1,
            matrix.A2, matrix.B2, matrix.C2, matrix.D2,
            matrix.A3, matrix.B3, matrix.C3, matrix.D3,
            matrix.A4, matrix.B4, matrix.C4, matrix.D4);
    }

    private static Model3DGroup LoadPointCloud(string path, CancellationToken cancellationToken)
    {
        var xyzCloud = PCDReader.Read<PointXYZ>(path);
        var positions = new Point3DCollection();
        var triangleIndices = new Int32Collection();

        var totalPoints = xyzCloud.Points.Count;
        if (totalPoints == 0)
            throw new InvalidOperationException("The point cloud is empty.");

        var pointSize = totalPoints > 10000 ? 0.05d : totalPoints > 1000 ? 0.1d : 0.2d;
        var step = Math.Max(1, totalPoints / 50000);
        var vertexIndex = 0;

        for (var i = 0; i < totalPoints; i += step)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var point = xyzCloud.Points[i];
            var halfSize = pointSize / 2;
            var baseIndex = vertexIndex;

            positions.Add(new Point3D(point.X - halfSize, point.Y - halfSize, point.Z + halfSize));
            positions.Add(new Point3D(point.X + halfSize, point.Y - halfSize, point.Z + halfSize));
            positions.Add(new Point3D(point.X + halfSize, point.Y + halfSize, point.Z + halfSize));
            positions.Add(new Point3D(point.X - halfSize, point.Y + halfSize, point.Z + halfSize));
            positions.Add(new Point3D(point.X - halfSize, point.Y - halfSize, point.Z - halfSize));
            positions.Add(new Point3D(point.X + halfSize, point.Y - halfSize, point.Z - halfSize));
            positions.Add(new Point3D(point.X + halfSize, point.Y + halfSize, point.Z - halfSize));
            positions.Add(new Point3D(point.X - halfSize, point.Y + halfSize, point.Z - halfSize));

            triangleIndices.Add(baseIndex + 0); triangleIndices.Add(baseIndex + 1); triangleIndices.Add(baseIndex + 2);
            triangleIndices.Add(baseIndex + 0); triangleIndices.Add(baseIndex + 2); triangleIndices.Add(baseIndex + 3);
            triangleIndices.Add(baseIndex + 4); triangleIndices.Add(baseIndex + 6); triangleIndices.Add(baseIndex + 5);
            triangleIndices.Add(baseIndex + 4); triangleIndices.Add(baseIndex + 7); triangleIndices.Add(baseIndex + 6);
            triangleIndices.Add(baseIndex + 4); triangleIndices.Add(baseIndex + 0); triangleIndices.Add(baseIndex + 3);
            triangleIndices.Add(baseIndex + 4); triangleIndices.Add(baseIndex + 3); triangleIndices.Add(baseIndex + 7);
            triangleIndices.Add(baseIndex + 1); triangleIndices.Add(baseIndex + 5); triangleIndices.Add(baseIndex + 6);
            triangleIndices.Add(baseIndex + 1); triangleIndices.Add(baseIndex + 6); triangleIndices.Add(baseIndex + 2);
            triangleIndices.Add(baseIndex + 3); triangleIndices.Add(baseIndex + 2); triangleIndices.Add(baseIndex + 6);
            triangleIndices.Add(baseIndex + 3); triangleIndices.Add(baseIndex + 6); triangleIndices.Add(baseIndex + 7);
            triangleIndices.Add(baseIndex + 4); triangleIndices.Add(baseIndex + 5); triangleIndices.Add(baseIndex + 1);
            triangleIndices.Add(baseIndex + 4); triangleIndices.Add(baseIndex + 1); triangleIndices.Add(baseIndex + 0);

            vertexIndex += 8;
        }

        var geometry = new MeshGeometry3D
        {
            Positions = positions,
            TriangleIndices = triangleIndices,
        };
        geometry.Freeze();

        var model = new GeometryModel3D
        {
            Geometry = geometry,
            Material = CreateMaterial(Color.FromRgb(0x60, 0x80, 0xFF)),
            BackMaterial = CreateMaterial(Color.FromRgb(0x60, 0x80, 0xFF)),
        };
        model.Freeze();

        var group = new Model3DGroup();
        group.Children.Add(model);
        group.Freeze();
        return group;
    }
}
