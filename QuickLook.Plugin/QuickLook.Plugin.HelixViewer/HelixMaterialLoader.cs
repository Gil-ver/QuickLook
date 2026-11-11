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
using System;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AssimpMaterial = Assimp.Material;
using WpfMaterial = System.Windows.Media.Media3D.Material;

namespace QuickLook.Plugin.HelixViewer;

internal static class HelixMaterialLoader
{
    private static readonly Color DefaultColor = Color.FromRgb(0xA0, 0xA0, 0xA0);
    private static readonly WpfMaterial DefaultMaterial = CreateSolidMaterial(DefaultColor);

    public static WpfMaterial[] CreateMaterials(Scene scene, string modelPath, CancellationToken cancellationToken)
    {
        var count = Math.Max(1, scene.MaterialCount);
        var materials = new WpfMaterial[count];

        for (var i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var material = i < scene.MaterialCount ? scene.Materials[i] : null;
            materials[i] = CreateMaterial(scene, material, Path.GetDirectoryName(modelPath), cancellationToken);
        }

        return materials;
    }

    public static WpfMaterial CreateSolidMaterial(Color color)
    {
        var material = new System.Windows.Media.Media3D.DiffuseMaterial(
            new SolidColorBrush(color));
        material.Freeze();
        return material;
    }

    public static WpfMaterial GetMaterial(WpfMaterial[] materials, int index)
    {
        if (materials == null || materials.Length == 0)
            return DefaultMaterial;

        if (index < 0 || index >= materials.Length)
            return materials[0] ?? DefaultMaterial;

        return materials[index] ?? DefaultMaterial;
    }

    private static WpfMaterial CreateMaterial(
        Scene scene,
        AssimpMaterial material,
        string baseDirectory,
        CancellationToken cancellationToken)
    {
        if (material == null)
            return DefaultMaterial;

        var diffuseColor = GetDiffuseColor(material);
        var brush = CreateBrush(scene, material, baseDirectory, diffuseColor, cancellationToken);
        var group = new System.Windows.Media.Media3D.MaterialGroup();

        var diffuse = new System.Windows.Media.Media3D.DiffuseMaterial(brush);
        diffuse.Freeze();
        group.Children.Add(diffuse);

        group.Freeze();
        return group;
    }

    private static Brush CreateBrush(
        Scene scene,
        AssimpMaterial material,
        string baseDirectory,
        Color diffuseColor,
        CancellationToken cancellationToken)
    {
        if (material.HasTextureDiffuse)
        {
            var texture = TryLoadTexture(scene, material.TextureDiffuse, baseDirectory, cancellationToken);
            if (texture != null)
            {
                var imageBrush = new ImageBrush(texture)
                {
                    Stretch = Stretch.Fill,
                    Opacity = GetOpacity(material, diffuseColor),
                };
                imageBrush.Freeze();
                return imageBrush;
            }
        }

        var solidBrush = new SolidColorBrush(diffuseColor);
        solidBrush.Freeze();
        return solidBrush;
    }

    private static ImageSource TryLoadTexture(
        Scene scene,
        TextureSlot slot,
        string baseDirectory,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (slot.TextureIndex >= 0 && slot.TextureIndex < scene.TextureCount)
        {
            var embedded = scene.Textures[slot.TextureIndex];
            if (embedded != null && embedded.IsCompressed
                && embedded.CompressedData != null && embedded.CompressedData.Length > 0)
            {
                using var stream = new MemoryStream(embedded.CompressedData);
                return DecodeImage(stream);
            }
        }

        var path = slot.FilePath;
        if (string.IsNullOrWhiteSpace(path))
            return null;

        if (!Path.IsPathRooted(path))
            path = Path.Combine(baseDirectory ?? string.Empty, path);

        if (!File.Exists(path))
            return null;

        using var file = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        return DecodeImage(file);
    }

    private static ImageSource DecodeImage(Stream stream)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    private static Color GetDiffuseColor(AssimpMaterial material)
    {
        Color color;
        if (material.HasColorDiffuse)
            color = ToColor(material.ColorDiffuse);
        else if (material.HasColorAmbient)
            color = ToColor(material.ColorAmbient);
        else
            color = DefaultColor;

        var opacity = GetOpacity(material, color);
        color.A = (byte)Math.Round(255d * opacity);
        return color;
    }

    private static double GetOpacity(AssimpMaterial material, Color color)
    {
        var opacity = material.HasOpacity ? Clamp01(material.Opacity) : 1d;
        return opacity * (color.A / 255d);
    }

    private static Color ToColor(Color4D color)
    {
        return Color.FromArgb(ToByte(color.A), ToByte(color.R), ToByte(color.G), ToByte(color.B));
    }

    private static byte ToByte(float value)
    {
        return (byte)Math.Round(Clamp01(value) * 255d);
    }

    private static double Clamp01(double value)
    {
        return Math.Max(0d, Math.Min(1d, value));
    }
}
