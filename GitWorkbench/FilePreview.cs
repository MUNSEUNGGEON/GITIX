using System.IO;
using System.Windows.Media.Imaging;

namespace GitWorkbench;

internal sealed record ImageSide(BitmapSource? Image, string Description);
internal sealed record ImageComparison(string LeftLabel, ImageSide Left, string RightLabel, ImageSide Right);

internal sealed class FilePreview(GitClient git)
{
    private const int ByteLimit = 12 * 1024 * 1024;
    private const int HtmlByteLimit = 2 * 1024 * 1024;
    private const int PixelLimit = 32_000_000;
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico" };

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path));
    public static bool IsHtml(string path)
    {
        string extension = Path.GetExtension(path);
        return extension.Equals(".html", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".htm", StringComparison.OrdinalIgnoreCase);
    }

    public Task<ImageComparison> Compare(string repository, ChangedFile file, bool staged, CancellationToken token) =>
        Compare(repository, file, staged, ByteLimit, "이미지",
            (bytes, cancellation) => Task.Run(() => Decode(bytes), cancellation), token);

    public async Task<ImageComparison> CompareHtml(string repository, ChangedFile file, bool staged,
        string browserDataPath, CancellationToken token)
    {
        using var renderer = new HtmlPreview(browserDataPath);
        return await Compare(repository, file, staged, HtmlByteLimit, "HTML", renderer.Render, token);
    }

    private async Task<ImageComparison> Compare(string repository, ChangedFile file, bool staged, int byteLimit,
        string format, Func<byte[], CancellationToken, Task<ImageSide>> render, CancellationToken token)
    {
        string oldPath = file.PreviousPath ?? file.Path;
        string? leftObject = staged
            ? file.State[0] == 'A' ? null : "HEAD:" + oldPath
            : file.Untracked ? null : ":" + file.Path;
        var left = await ReadSide(() => leftObject is null ? Task.FromResult<byte[]?>(null)
            : git.ReadBlob(repository, leftObject, byteLimit, token));
        var right = await ReadSide(() => staged
            ? file.State[0] == 'D' ? Task.FromResult<byte[]?>(null) : git.ReadBlob(repository, ":" + file.Path, byteLimit, token)
            : ReadWorkingFile(repository, file.Path, byteLimit, token));
        return new(staged ? "이전 커밋 (HEAD)" : "스테이징 (Index)", left,
            staged ? "스테이징 (Index)" : "작업 폴더", right);

        async Task<ImageSide> ReadSide(Func<Task<byte[]?>> read)
        {
            try
            {
                var bytes = await read();
                token.ThrowIfCancellationRequested();
                return bytes is null ? new(null, $"이 버전에 {format} 파일이 없습니다.") : await render(bytes, token);
            }
            catch (PreviewLimitException)
            {
                return new(null, format == "HTML" ? "HTML 미리보기 크기 제한(2 MiB)을 넘었습니다."
                    : "미리보기 크기 제한을 넘었습니다. (12 MiB 또는 3,200만 픽셀)");
            }
            catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException
                or NotSupportedException or FormatException or InvalidOperationException)
            {
                return new(null, $"{format} 파일을 읽을 수 없습니다. 형식 또는 파일 상태를 확인하세요.");
            }
        }
    }

    private static async Task<byte[]?> ReadWorkingFile(string repository, string path, int byteLimit, CancellationToken token)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repository));
        string file = Path.GetFullPath(path, root);
        var relative = Path.GetRelativePath(root, file);
        if (relative == "." || Path.IsPathRooted(relative) || relative.Split(Path.DirectorySeparatorChar)[0] == "..")
            throw new IOException("저장소 범위 밖의 파일입니다.");
        if (!File.Exists(file)) return null;
        for (string? part = file; part is not null && !part.Equals(root, StringComparison.OrdinalIgnoreCase); part = Path.GetDirectoryName(part))
            if ((File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("연결된 파일이나 폴더는 미리 볼 수 없습니다.");
        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 65536, useAsync: true);
        if (stream.Length > byteLimit) throw new PreviewLimitException();
        return await GitClient.ReadLimited(stream, byteLimit, token);
    }

    private static ImageSide Decode(byte[] bytes)
    {
        using var input = new MemoryStream(bytes, writable: false);
        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnDemand);
        if (decoder.Frames.Count == 0) return new(null, "표시할 이미지가 없습니다.");
        var frame = decoder.Frames[0];
        int width = frame.PixelWidth, height = frame.PixelHeight;
        if ((long)width * height > PixelLimit) throw new PreviewLimitException();
        using var source = new MemoryStream(bytes, writable: false);
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.StreamSource = source;
        if (width >= height && width > 1200) bitmap.DecodePixelWidth = 1200;
        else if (height > 1200) bitmap.DecodePixelHeight = 1200;
        bitmap.EndInit();
        bitmap.Freeze();
        return new(bitmap, $"{width:N0} × {height:N0} px");
    }
}
