namespace Loadpath.Cli;

/// <summary>Files the program writes, and how it keeps from destroying others.</summary>
internal static class OutputFile
{
    /// <summary>Refuses, before any work is done, what must not or cannot be written.</summary>
    /// <param name="read">Files that are read in the same run.</param>
    /// <param name="written">Files that are to be written; null for those nobody asked for.</param>
    public static void Check(IEnumerable<string?> read, IEnumerable<string?> written)
    {
        // Names that differ only in capitals are one file on Windows, on most Macs and on drives shared with them.
        Dictionary<string, (string Real, string What)> taken = new(StringComparer.OrdinalIgnoreCase);
        foreach (string input in read.OfType<string>())
        {
            taken.TryAdd(Real(input), (Real(input), $"{input}, which is read"));
        }
        foreach (string output in written.OfType<string>())
        {
            string real = Real(output);
            if (Directory.Exists(real) || Path.EndsInDirectorySeparator(output) || Path.GetFileName(real).Length == 0)
            {
                throw new UserException($"cannot write {output}: it is a folder, and a file name is needed");
            }
            if (!Directory.Exists(Path.GetDirectoryName(real)))
            {
                throw new UserException($"cannot write {output}: there is no folder {Path.GetDirectoryName(real)}");
            }
            if (!taken.TryAdd(real, (real, $"{output}, which is written too")))
            {
                (string other, string what) = taken[real];
                throw new UserException($"cannot write {output}: {(other == real ? "it is" : "many systems take it for")} the same file as {what}");
            }
        }
    }

    /// <summary>Writes a file in one go, so that a failure never leaves half of one behind.</summary>
    public static void Write(string path, Action<Stream> write)
    {
        // A name nobody else has, so that nothing is written over on the way either.
        string part = $"{path}.{Guid.NewGuid():N}.part";
        try
        {
            using (FileStream stream = new(part, FileMode.CreateNew, FileAccess.Write))
            {
                write(stream);
            }
            File.Move(part, path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new UserException($"cannot write {path}: {e.Message}");
        }
        finally
        {
            if (File.Exists(part)) // it has its final name by now unless something went wrong
            {
                File.Delete(part);
            }
        }
    }

    /// <summary>The full path with every link on the way followed, whether or not the file exists.</summary>
    private static string Real(string path)
    {
        const int MostLinks = 40; // as many as Linux follows
        string full = Path.GetFullPath(path);
        for (int links = 0; links < MostLinks; links++)
        {
            string? next = FollowOne(full);
            if (next is null)
            {
                break;
            }
            full = next;
        }
        return Path.TrimEndingDirectorySeparator(full);
    }

    /// <summary>The path with the first link in it replaced by where it leads, or null if there is none.</summary>
    private static string? FollowOne(string full)
    {
        string at = Path.GetPathRoot(full)!;
        string[] parts = full[at.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            at = Path.Combine(at, parts[i]);
            if (new FileInfo(at).LinkTarget is string target)
            {
                return Path.GetFullPath(Path.Combine([Path.GetDirectoryName(at)!, target, .. parts[(i + 1)..]]));
            }
        }
        return null;
    }
}
