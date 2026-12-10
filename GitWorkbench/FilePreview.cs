using System.IO;
using System.Windows.Media.Imaging;

namespace GitWorkbench;

internal sealed record ImageSide(BitmapSource? Image, string Description);
internal sealed record ImageComparison(string LeftLabel, ImageSide Left, string RightLabel, ImageSide Right);

internal sealed class FilePreview(GitClient git)
{
    private const int ByteLimit = 12 * 1024 * 1024;
    private const int PixelLimit = 32_000_000;
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico" };

    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path));

    public async Task<ImageComparison> Compare(string repository, ChangedFile file, bool staged, CancellationToken token)
    {
        string oldPath = file.PreviousPath ?? file.Path;
        var left = staged
            ? await ReadSide(() => file.State[0] == 'A' ? Task.FromResult<byte[]?>(null)
                : git.ReadBlob(repository, "HEAD:" + oldPath, ByteLimit, token), token)
            : await ReadSide(() => file.Untracked ? Task.FromResult<byte[]?>(null)
                : git.ReadBlob(repository, ":" + file.Path, ByteLimit, token), token);
        var right = staged
            ? await ReadSide(() => file.State[0] == 'D' ? Task.FromResult<byte[]?>(null)
                : git.ReadBlob(repository, ":" + file.Path, ByteLimit, token), token)
            : await ReadSide(() => ReadWorkingFile(repository, file.Path, token), token);
        return new(staged ? "이전 커밋 (HEAD)" : "스테이징 (Index)", left,
            staged ? "스테이징 (Index)" : "작업 폴더", right);
    }

    private static async Task<byte[]?> ReadWorkingFile(string repository, string path, CancellationToken token)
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
        if (stream.Length > ByteLimit) throw new PreviewLimitException();
        return await GitClient.ReadLimited(stream, ByteLimit, token);
    }

    private static async Task<ImageSide> ReadSide(Func<Task<byte[]?>> read, CancellationToken token)
    {
        try
        {
            var bytes = await read();
            if (bytes is null) return new(null, "이 버전에 이미지가 없습니다.");
            return await Task.Run(() => Decode(bytes), token);
        }
        catch (PreviewLimitException) { return new(null, "미리보기 크기 제한을 넘었습니다. (12 MiB 또는 3,200만 픽셀)"); }
        catch (Exception error) when (error is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException
            or FormatException or InvalidOperationException)
        {
            return new(null, "이미지를 읽을 수 없습니다. 형식 또는 파일 상태를 확인하세요.");
        }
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
