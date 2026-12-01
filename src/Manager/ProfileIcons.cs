using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Windows.Graphics.Imaging;

namespace SnowMira;

internal sealed class ProfileIcons
{
    private static readonly int[] Sizes = [16, 24, 32, 48, 64, 128, 256];
    private static readonly Color[] Colors =
    [
        Color.FromArgb(42, 90, 119), Color.FromArgb(49, 103, 88), Color.FromArgb(100, 77, 135),
        Color.FromArgb(128, 77, 70), Color.FromArgb(58, 89, 145), Color.FromArgb(88, 100, 53)
    ];

    public bool HasCustom(Profile profile) => File.Exists(CustomPath(profile)) || CustomReference(profile) is not null;

    public void SetCustom(Profile profile, string source)
    {
        using var file = File.OpenRead(source);
        if (file.Length is < 1 or > 8 * 1024 * 1024)
            throw new UserError("请选择不超过 8 MB 的 ICO 或 PNG 图标。");

        var raw = new byte[file.Length];
        file.ReadExactly(raw);
        SetCustomBytes(profile, raw, Path.GetExtension(source).Equals(".ico", StringComparison.OrdinalIgnoreCase));
    }

    public void SetCustomBytes(Profile profile, byte[] raw, bool isIco = false)
    {
        if (raw.Length is < 1 or > 8 * 1024 * 1024)
            throw new UserError("请选择不超过 8 MB 的 ICO 或 PNG 图标。");

        byte[] iconData;
        try
        {
            if (isIco)
            {
                iconData = raw;
            }
            else
            {
                using var stream = new MemoryStream(raw, writable: false);
                using var image = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
                if (image.Width > 4096 || image.Height > 4096)
                    throw new UserError("请选择尺寸不超过 4096 × 4096 的图标。");
                iconData = Encode(size => RenderImage(image, size));
            }
        }
        catch (Exception error) when (error is ArgumentException or System.Runtime.InteropServices.ExternalException
            or OutOfMemoryException or FormatException)
        {
            throw new UserError("无法读取图标，请选择有效的 ICO 或 PNG 文件。");
        }

        LocalFiles.WriteBytes(CustomPath(profile), iconData);
        EnvironmentSettings.Update(profile, settings => settings with { Icon = null });
    }

    public void Reset(Profile profile)
    {
        File.Delete(CustomPath(profile));
        PruneGeneratedIcons(IconDirectory(profile), keepPath: null);
        EnvironmentSettings.Update(profile, settings => settings with { Icon = null });
    }

    public static async Task<(byte[] Bytes, string ContentType, int Width, int Height, bool IsIco)> PreparePreviewAsync(byte[] bytes, string? extension = null)
    {
        if (bytes.Length is < 1 or > 32 * 1024 * 1024)
            throw new UserError("请选择不超过 32 MB 的图片文件。");

        var ext = extension?.ToLowerInvariant();
        if (ext == ".svg" || LooksLikeSvg(bytes))
            return (bytes, "image/svg+xml", 0, 0, false);

        if (ext == ".ico" || (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0))
            return (bytes, "image/x-icon", 0, 0, true);

        try
        {
            using var ms = new MemoryStream(bytes, writable: false);
            using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);
            int width = img.Width, height = img.Height;
            if (width <= 0 || height <= 0)
                throw new UserError("图片尺寸无效。");

            var nativeMime = NativeBrowserMime(img.RawFormat);
            if (nativeMime is not null)
                return (bytes, nativeMime, width, height, false);

            using var bmp = new Bitmap(img);
            using var png = new MemoryStream();
            bmp.Save(png, ImageFormat.Png);
            return (png.ToArray(), "image/png", width, height, false);
        }
        catch (UserError)
        {
            throw;
        }
        catch
        {
            try
            {
                using var inputMs = new MemoryStream(bytes, writable: false);
                using var input = inputMs.AsRandomAccessStream();
                var decoder = await BitmapDecoder.CreateAsync(input);
                int width = (int)decoder.PixelWidth, height = (int)decoder.PixelHeight;
                if (width <= 0 || height <= 0)
                    throw new UserError("图片尺寸无效。");

                if (ext == ".webp")
                    return (bytes, "image/webp", width, height, false);

                var pixels = await decoder.GetPixelDataAsync(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Straight,
                    new BitmapTransform(),
                    ExifOrientationMode.RespectExifOrientation,
                    ColorManagementMode.DoNotColorManage);
                var raw = pixels.DetachPixelData();

                using var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                var rect = new Rectangle(0, 0, width, height);
                var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try { Marshal.Copy(raw, 0, data.Scan0, raw.Length); }
                finally { bmp.UnlockBits(data); }

                using var png = new MemoryStream();
                bmp.Save(png, ImageFormat.Png);
                return (png.ToArray(), "image/png", width, height, false);
            }
            catch (UserError)
            {
                throw;
            }
            catch
            {
                throw new UserError("无法解码所选图片，请确认文件未损坏且受 Windows 图片解码器支持。");
            }
        }
    }

    private static string? NativeBrowserMime(ImageFormat format)
    {
        if (format.Guid == ImageFormat.Png.Guid) return "image/png";
        if (format.Guid == ImageFormat.Jpeg.Guid) return "image/jpeg";
        if (format.Guid == ImageFormat.Gif.Guid) return "image/gif";
        if (format.Guid == ImageFormat.Bmp.Guid) return "image/bmp";
        return null;
    }

    private static bool LooksLikeSvg(byte[] bytes)
    {
        var head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 256)).TrimStart();
        return head.StartsWith("<svg", StringComparison.OrdinalIgnoreCase) ||
               (head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase) && head.Contains("<svg", StringComparison.OrdinalIgnoreCase));
    }

    public string Resolve(Profile profile)
    {
        if (CustomReference(profile) is { } configured) return configured;
        var directory = IconDirectory(profile);
        var custom = CustomPath(profile);
        if (File.Exists(custom))
        {
            var bytes = File.ReadAllBytes(custom);
            var path = Path.Combine(directory, $"custom-{Digest(bytes)}.ico");
            if (!File.Exists(path))
            {
                LocalFiles.WriteBytes(path, bytes);
                PruneGeneratedIcons(directory, path);
            }
            return path;
        }

        var glyph = StringInfo.GetNextTextElement(profile.Name.TrimStart());
        var target = Path.Combine(directory, $"initial-v2-{Digest(Encoding.UTF8.GetBytes(glyph))}.ico");
        if (!File.Exists(target))
        {
            var color = Colors[profile.Id.ToByteArray()[0] % Colors.Length];
            LocalFiles.WriteBytes(target, Encode(size => RenderInitial(glyph, color, size)));
            PruneGeneratedIcons(directory, target);
        }
        return target;
    }

    private static void PruneGeneratedIcons(string directory, string? keepPath)
    {
        if (!Directory.Exists(directory)) return;
        foreach (var file in Directory.EnumerateFiles(directory, "*.ico"))
        {
            var name = Path.GetFileName(file);
            if (!name.StartsWith("custom-", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("initial-v2-", StringComparison.OrdinalIgnoreCase))
                continue;
            if (keepPath is not null && string.Equals(file, keepPath, StringComparison.OrdinalIgnoreCase))
                continue;
            try { File.Delete(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    private static string? CustomReference(Profile profile)
    {
        var icon = profile.Settings?.Icon?.Replace('\\', '/');
        return icon is null || icon.StartsWith(".snowmira/icons/initial-v2-", StringComparison.OrdinalIgnoreCase) ||
            icon.StartsWith(".snowmira/icons/custom-", StringComparison.OrdinalIgnoreCase)
            ? null : Path.GetFullPath(icon, profile.Root);
    }
    private static string IconDirectory(Profile profile) => Path.Combine(profile.Root, ".snowmira", "icons");
    private string CustomPath(Profile profile) => Path.Combine(IconDirectory(profile), "selected.ico");

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes))[..16];

    private static Bitmap RenderInitial(string glyph, Color color, int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        using var background = new SolidBrush(color);
        graphics.FillEllipse(background, 0.5f, 0.5f, size - 1f, size - 1f);

        using var family = new FontFamily("Microsoft YaHei UI");
        using var path = new GraphicsPath();
        path.AddString(glyph, family, (int)FontStyle.Bold, size * 0.62f, PointF.Empty, StringFormat.GenericTypographic);
        var bounds = path.GetBounds();
        if (!bounds.IsEmpty)
        {
            using var matrix = new Matrix();
            matrix.Translate((size - bounds.Width) / 2f - bounds.X, (size - bounds.Height) / 2f - bounds.Y);
            path.Transform(matrix);
            graphics.FillPath(Brushes.White, path);
        }
        return bitmap;
    }

    private static Bitmap RenderImage(Image image, int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        var scale = size / (float)Math.Max(image.Width, image.Height);
        var width = image.Width * scale;
        var height = image.Height * scale;
        graphics.DrawImage(image, (size - width) / 2, (size - height) / 2, width, height);
        return bitmap;
    }

    private static byte[] Encode(Func<int, Bitmap> render)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        writer.Write((ushort)0);
        writer.Write((ushort)1);
        writer.Write((ushort)Sizes.Length);

        var offset = 6 + Sizes.Length * 16;
        var frames = new List<byte[]>(Sizes.Length);
        foreach (var size in Sizes)
        {
            using var frame = render(size);
            using var png = new MemoryStream();
            frame.Save(png, ImageFormat.Png);
            var bytes = png.ToArray();
            frames.Add(bytes);
            writer.Write((byte)size);
            writer.Write((byte)size);
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)32);
            writer.Write(bytes.Length);
            writer.Write(offset);
            offset += bytes.Length;
        }
        foreach (var frame in frames) writer.Write(frame);
        return file.ToArray();
    }

}
