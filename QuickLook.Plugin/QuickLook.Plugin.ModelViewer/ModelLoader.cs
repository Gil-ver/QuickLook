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
using Assimp.Unmanaged;
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using WpfVector3D = System.Windows.Media.Media3D.Vector3D;

namespace QuickLook.Plugin.ModelViewer;

internal sealed class ModelLoadResult
{
    public Model3DGroup Model { get; set; }
    public int Triangles { get; set; }
    public int Meshes { get; set; }
    public Exception Error { get; set; }
    public bool TooLarge { get; set; }
    public Rect3D Bounds { get; set; }
}

internal static class ModelLoader
{
    static ModelLoader()
    {
        try
        {
            var directory = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var architecture = Environment.Is64BitProcess ? "win-x64" : "win-x86";
            var native = Path.Combine(directory ?? string.Empty, "runtimes", architecture, "native", "assimp.dll");

            if (File.Exists(native) && !AssimpLibrary.Instance.IsLibraryLoaded)
                AssimpLibrary.Instance.LoadLibrary(native);
        }
        catch
        {
            // AssimpNet will try its default search paths when the first model is opened.
        }
    }
    public static ModelLoadResult Load(string path, int maxTriangles, CancellationToken cancellationToken)
    {
        try
        {
            var steps = PostProcessSteps.Triangulate
                        | PostProcessSteps.GenerateSmoothNormals
                        | PostProcessSteps.JoinIdenticalVertices
                        | PostProcessSteps.PreTransformVertices
                        | PostProcessSteps.RemoveRedundantMaterials
                        | PostProcessSteps.ValidateDataStructure
                        | PostProcessSteps.SortByPrimitiveType;

            using var context = new AssimpContext();
            var scene = context.ImportFile(path, steps);
            cancellationToken.ThrowIfCancellationRequested();

            var group = new Model3DGroup();
            var triangles = 0;
            var bounds = Rect3D.Empty;
            var meshes = 0;

            foreach (var mesh in scene.Meshes)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (mesh.VertexCount == 0 || mesh.FaceCount == 0)
                    continue;

                if (maxTriangles > 0 && triangles + mesh.FaceCount > maxTriangles)
                {
                    return new ModelLoadResult
                    {
                        Triangles = triangles + mesh.FaceCount,
                        Meshes = meshes + 1,
                        TooLarge = true,
                    };
                }

                var geometry = CreateGeometry(mesh);
                if (geometry == null)
                    continue;

                bounds.Union(geometry.Bounds);
                var material = CreateMaterial(scene, mesh);
                var model = new GeometryModel3D(geometry, material)
                {
                    BackMaterial = material,
                };
                model.Freeze();
                group.Children.Add(model);

                triangles += mesh.FaceCount;
                meshes++;
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (group.Children.Count == 0)
                return new ModelLoadResult { Error = new InvalidOperationException("No renderable geometry found.") };

            group.Freeze();

            return new ModelLoadResult
            {
                Model = group,
                Bounds = bounds,
                Triangles = triangles,
                Meshes = meshes,
            };
        }
        catch (OperationCanceledException)
        {
            return new ModelLoadResult();
        }
        catch (Exception e)
        {
            return new ModelLoadResult { Error = e };
        }
    }

    private static MeshGeometry3D CreateGeometry(Mesh mesh)
    {
        var positions = new Point3DCollection(mesh.VertexCount);
        for (var i = 0; i < mesh.VertexCount; i++)
        {
            var v = mesh.Vertices[i];
            positions.Add(new Point3D(v.X, v.Y, v.Z));
        }

        var indices = new Int32Collection(mesh.FaceCount * 3);
        foreach (var face in mesh.Faces)
        {
            if (face.Indices.Count < 3)
                continue;

            indices.Add(face.Indices[0]);
            indices.Add(face.Indices[1]);
            indices.Add(face.Indices[2]);
        }

        if (indices.Count == 0)
            return null;

        var geometry = new MeshGeometry3D
        {
            Positions = positions,
            TriangleIndices = indices,
        };

        if (mesh.Normals != null && mesh.Normals.Count == mesh.VertexCount)
        {
            var normals = new Vector3DCollection(mesh.VertexCount);
            foreach (var normal in mesh.Normals)
                normals.Add(new WpfVector3D(normal.X, normal.Y, normal.Z));
            geometry.Normals = normals;
        }
        else
        {
            geometry.Normals = CalculateNormals(positions, indices);
        }

        if (mesh.TextureCoordinateChannels != null &&
            mesh.TextureCoordinateChannels.Length > 0 &&
            mesh.TextureCoordinateChannels[0].Count == mesh.VertexCount)
        {
            var textureCoordinates = new PointCollection(mesh.VertexCount);
            foreach (var uv in mesh.TextureCoordinateChannels[0])
                textureCoordinates.Add(new Point(uv.X, uv.Y));
            geometry.TextureCoordinates = textureCoordinates;
        }

        geometry.Freeze();
        return geometry;
    }

    private static Vector3DCollection CalculateNormals(Point3DCollection positions, Int32Collection indices)
    {
        var normals = new Vector3DCollection(positions.Count);

        for (var i = 0; i < positions.Count; i++)
            normals.Add(new WpfVector3D());

        for (var i = 0; i + 2 < indices.Count; i += 3)
        {
            var a = positions[indices[i]];
            var b = positions[indices[i + 1]];
            var c = positions[indices[i + 2]];

            var normal = WpfVector3D.CrossProduct(b - a, c - a);
            normals[indices[i]] += normal;
            normals[indices[i + 1]] += normal;
            normals[indices[i + 2]] += normal;
        }

        for (var i = 0; i < normals.Count; i++)
        {
            var normal = normals[i];
            if (normal.LengthSquared > 0)
            {
                normal.Normalize();
                normals[i] = normal;
            }
            else
            {
                normals[i] = new WpfVector3D(0, 1, 0);
            }
        }

        return normals;
    }

    private static System.Windows.Media.Media3D.Material CreateMaterial(Scene scene, Mesh mesh)
    {
        var color = Color.FromRgb(0xC8, 0xC8, 0xC8);

        if (mesh.MaterialIndex >= 0 && mesh.MaterialIndex < scene.MaterialCount)
        {
            var material = scene.Materials[mesh.MaterialIndex];
            var diffuse = material.ColorDiffuse;

            if (diffuse.R + diffuse.G + diffuse.B > 0.15f)
            {
                color = Color.FromRgb(
                    ToByte(diffuse.R),
                    ToByte(diffuse.G),
                    ToByte(diffuse.B));
            }
        }

        var group = new MaterialGroup();
        group.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
        group.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)), 16d));
        group.Freeze();
        return group;
    }

    private static byte ToByte(float value)
    {
        var v = (int)Math.Round(Math.Max(0f, Math.Min(1f, value)) * 255f);
        return (byte)v;
    }
}
