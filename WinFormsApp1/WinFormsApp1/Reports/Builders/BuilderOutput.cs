using System;
using System.IO;

namespace Lab3.Builders;

internal static class BuilderOutput
{
    // Render to a sibling file first: a builder failure must not destroy an existing report.
    internal static void Save(string path, Action<Stream> write)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var destination = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(destination)
            ?? throw new ArgumentException("Укажите путь к файлу отчёта.", nameof(path));
        var temporary = Path.Combine(directory, $".lab3-{Guid.NewGuid():N}.tmp");
        using var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        try
        {
            write(stream);
            stream.Dispose();
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            stream.Dispose();
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }
}
