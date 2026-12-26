namespace DocIndexPipeline.Infrastructure.Storage;

/// <summary>Persiste arquivos sob StoragePath com proteção contra path traversal.</summary>
public sealed class FileStorage
{
    public string RootPath { get; }

    public FileStorage(string rootPath)
    {
        RootPath = rootPath;
        Directory.CreateDirectory(rootPath);
    }

    /// <summary>Grava o conteúdo e retorna o caminho relativo ao root.</summary>
    public async Task<string> SaveAsync(string documentId, int version, string fileName, Stream content, CancellationToken ct)
    {
        var dir = Path.Combine(RootPath, documentId);
        Directory.CreateDirectory(dir);
        var safeName = Path.GetFileName(fileName).Replace("..", string.Empty);
        var full = Path.Combine(dir, $"{version}_{safeName}");
        await using (var fs = new FileStream(full, FileMode.Create, FileAccess.Write, FileShare.None, 64 * 1024,
                         FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            await content.CopyToAsync(fs, ct);
        }
        return Path.GetRelativePath(RootPath, full);
    }

    /// <summary>Move um arquivo temporário já gravado para o destino final.</summary>
    public string MoveIntoPlace(string tempPath, string documentId, int version, string fileName)
    {
        var dir = Path.Combine(RootPath, documentId);
        Directory.CreateDirectory(dir);
        var safeName = Path.GetFileName(fileName).Replace("..", string.Empty);
        var full = Path.Combine(dir, $"{version}_{safeName}");
        if (File.Exists(full)) File.Delete(full);
        File.Move(tempPath, full);
        return Path.GetRelativePath(RootPath, full);
    }

    /// <summary>Resolve caminho relativo para absoluto com validação anti path-traversal.</summary>
    public string ResolveFullPath(string relativePath)
    {
        var full = Path.GetFullPath(Path.Combine(RootPath, relativePath));
        var root = Path.GetFullPath(RootPath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(root, StringComparison.Ordinal))
            throw new InvalidOperationException("Path traversal detectado.");
        return full;
    }
}
