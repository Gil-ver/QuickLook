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
    public static Model3DGroup Load(string path, CancellationToken cancellationToken)
    {
        AssimpNative.Load();

        var extension = Path.GetExtension(path);
        if (extension.Equals(".pcd", StringComparison.OrdinalIgnoreCase))
            return LoadPointCloud(path, cancellationToken);

        using var context = new AssimpContext();
        var scene = ImportScene(context, path, extension);

        var geometries = new MeshGeometry3D[scene.MeshCount];

        for (var i = 0; i < scene.MeshCount; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            geometries[i] = CreateGeometry(scene.Meshes[i]);
        }

        var materials = HelixMaterialLoader.CreateMaterials(scene, path, cancellationToken);
        var materialIndices = scene.Meshes.Select(mesh => mesh.MaterialIndex).ToArray();

        var group = new Model3DGroup();
        var axisTransform = GetAxisTransform(scene);

        if (scene.RootNode != null)
        {
            AddNode(scene.RootNode, Matrix4x4.Identity, axisTransform, geometries, materialIndices, materials, group, cancellationToken);
        }
        else
        {
            var axisMatrixTransform = new MatrixTransform3D(axisTransform);
            axisMatrixTransform.Freeze();

            for (var i = 0; i < geometries.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AddMesh(geometries[i], axisMatrixTransform, HelixMaterialLoader.GetMaterial(materials, materialIndices[i]), group);
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (group.Children.Count == 0)
            throw new InvalidOperationException("No renderable geometry found in this file.");

        group.Freeze();
        return group;
    }

    private static string GetImportExtension(string extension)
    {
        return extension.Equals(".fbxbak", StringComparison.OrdinalIgnoreCase) ? ".fbx" : extension;
    }

    private static Scene ImportScene(AssimpContext context, string path, string extension)
    {
        // Native import resolves external MTL/texture paths. Use the stream path
        // for non-ASCII paths and unknown backup extensions.
        if (!extension.Equals(".fbxbak", StringComparison.OrdinalIgnoreCase)
            && path.All(ch => ch < 128))
        {
            try
            {
                return context.ImportFile(path, PostProcessSteps.Triangulate);
            }
            catch
            {
                // Fall back to the stream importer below.
            }
        }

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return context.ImportFileFromStream(
            stream, PostProcessSteps.Triangulate, GetImportExtension(extension));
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

        if (mesh.TextureCoordinateChannelCount > 0
            && mesh.TextureCoordinateChannels[0] is { } textureCoordinates
            && textureCoordinates.Count == mesh.VertexCount)
        {
            geometry.TextureCoordinates = [.. textureCoordinates.Select(uv =>
                new System.Windows.Point(uv.X, 1d - uv.Y))];
        }

        geometry.Freeze();
        return geometry;
    }

    private static void AddNode(
        Node node,
        Matrix4x4 parentTransform,
        Matrix3D axisTransform,
        MeshGeometry3D[] geometries,
        int[] materialIndices,
        System.Windows.Media.Media3D.Material[] materials,
        Model3DGroup group,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var worldTransform = node.Transform * parentTransform;
        var matrixTransform = new MatrixTransform3D(
            Matrix3D.Multiply(ToMatrix3D(worldTransform), axisTransform));
        matrixTransform.Freeze();

        foreach (var meshIndex in node.MeshIndices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (meshIndex < 0 || meshIndex >= geometries.Length)
                continue;

            AddMesh(
                geometries[meshIndex],
                matrixTransform,
                HelixMaterialLoader.GetMaterial(materials, materialIndices[meshIndex]),
                group);
        }

        foreach (var child in node.Children)
        {
            AddNode(child, worldTransform, axisTransform, geometries, materialIndices, materials, group, cancellationToken);
        }
    }

    private static void AddMesh(
        MeshGeometry3D geometry,
        Transform3D transform,
        System.Windows.Media.Media3D.Material material,
        Model3DGroup group)
    {
        if (geometry == null)
            return;

        var model = new GeometryModel3D
        {
            Geometry = geometry,
            Material = material,
            BackMaterial = material,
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

    private static Matrix3D GetAxisTransform(Scene scene)
    {
        if (scene.Metadata == null
            || !TryGetMetadataInt(scene.Metadata, "UpAxis", out var upAxis)
            || !TryGetMetadataInt(scene.Metadata, "FrontAxis", out var frontAxis)
            || !TryGetMetadataInt(scene.Metadata, "CoordAxis", out var coordAxis))
            return Matrix3D.Identity;

        if (upAxis is < 0 or > 2
            || frontAxis is < 0 or > 2
            || coordAxis is < 0 or > 2
            || upAxis == frontAxis
            || upAxis == coordAxis
            || frontAxis == coordAxis)
            return Matrix3D.Identity;

        var upSign = GetMetadataInt(scene.Metadata, "UpAxisSign", 1);
        var frontSign = GetMetadataInt(scene.Metadata, "FrontAxisSign", 1);
        var coordSign = GetMetadataInt(scene.Metadata, "CoordAxisSign", 1);

        var values = new double[3, 4];
        values[coordAxis, 0] = coordSign < 0 ? -1d : 1d;
        values[upAxis, 1] = upSign < 0 ? -1d : 1d;
        values[frontAxis, 2] = frontSign < 0 ? -1d : 1d;

        return new Matrix3D(
            values[0, 0], values[0, 1], values[0, 2], 0,
            values[1, 0], values[1, 1], values[1, 2], 0,
            values[2, 0], values[2, 1], values[2, 2], 0,
            0, 0, 0, 1);
    }

    private static int GetMetadataInt(Metadata metadata, string key, int fallback)
    {
        return TryGetMetadataInt(metadata, key, out var value) ? value : fallback;
    }

    private static bool TryGetMetadataInt(Metadata metadata, string key, out int value)
    {
        value = 0;
        if (metadata == null || !metadata.ContainsKey(key))
            return false;

        try
        {
            value = Convert.ToInt32(metadata[key].Data, System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        catch
        {
            return false;
        }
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
            Material = HelixMaterialLoader.CreateSolidMaterial(Color.FromRgb(0x60, 0x80, 0xFF)),
            BackMaterial = HelixMaterialLoader.CreateSolidMaterial(Color.FromRgb(0x60, 0x80, 0xFF)),
        };
        model.Freeze();

        var group = new Model3DGroup();
        group.Children.Add(model);
        group.Freeze();
        return group;
    }
}
