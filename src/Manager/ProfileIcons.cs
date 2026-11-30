using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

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
                if (image.RawFormat.Guid != ImageFormat.Png.Guid || image.Width > 4096 || image.Height > 4096)
                    throw new UserError("请选择尺寸不超过 4096 × 4096 的 PNG 图标。");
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
        EnvironmentSettings.Update(profile, settings => settings with { Icon = null });
    }

    public static async Task<(string DataUrl, int Width, int Height, bool IsIco)> DecodeForEditorAsync(byte[] bytes, string? extension = null)
    {
        if (bytes.Length is < 1 or > 16 * 1024 * 1024)
            throw new UserError("请选择不超过 16 MB 的图片文件。");

        var ext = extension?.ToLowerInvariant();
        if (ext == ".svg" || LooksLikeSvg(bytes))
            return ($"data:image/svg+xml;base64,{Convert.ToBase64String(bytes)}", 0, 0, false);

        if (ext == ".ico" || (bytes.Length >= 4 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0))
            return ($"data:image/x-icon;base64,{Convert.ToBase64String(bytes)}", 0, 0, true);

        try
        {
            using var input = new InMemoryRandomAccessStream();
            await input.WriteAsync(bytes.AsBuffer());
            input.Seek(0);
            var decoder = await BitmapDecoder.CreateAsync(input);
            var width = (int)decoder.PixelWidth;
            var height = (int)decoder.PixelHeight;
            if (width <= 0 || height <= 0 || width > 8192 || height > 8192)
                throw new UserError("图片尺寸过大或无效（最大支持 8192 × 8192）。");

            var pixels = await decoder.GetPixelDataAsync(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                new BitmapTransform(),
                ExifOrientationMode.RespectExifOrientation,
                ColorManagementMode.DoNotColorManage);

            using var output = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output);
            encoder.SetPixelData(
                BitmapPixelFormat.Bgra8,
                BitmapAlphaMode.Premultiplied,
                decoder.PixelWidth,
                decoder.PixelHeight,
                96,
                96,
                pixels.DetachPixelData());
            await encoder.FlushAsync();

            var pngBytes = new byte[output.Size];
            output.Seek(0);
            await output.ReadAsync(pngBytes.AsBuffer(), (uint)output.Size, InputStreamOptions.None);
            return ($"data:image/png;base64,{Convert.ToBase64String(pngBytes)}", width, height, false);
        }
        catch (UserError)
        {
            throw;
        }
        catch
        {
            try
            {
                using var ms = new MemoryStream(bytes, writable: false);
                using var img = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: true);
                using var png = new MemoryStream();
                img.Save(png, ImageFormat.Png);
                return ($"data:image/png;base64,{Convert.ToBase64String(png.ToArray())}", img.Width, img.Height, false);
            }
            catch
            {
                throw new UserError("无法解码所选图片，请确认文件未损坏且受 Windows 图片解码器支持。");
            }
        }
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
            if (!File.Exists(path)) LocalFiles.WriteBytes(path, bytes);
            return path;
        }

        var glyph = StringInfo.GetNextTextElement(profile.Name.TrimStart());
        var target = Path.Combine(directory, $"initial-v2-{Digest(Encoding.UTF8.GetBytes(glyph))}.ico");
        if (!File.Exists(target))
        {
            var color = Colors[profile.Id.ToByteArray()[0] % Colors.Length];
            LocalFiles.WriteBytes(target, Encode(size => RenderInitial(glyph, color, size)));
        }
        return target;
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
